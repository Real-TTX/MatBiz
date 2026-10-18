using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Invoicing.Data;
using MatBiz.Modules.Invoicing.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Invoicing.Pages;

/// <summary>An invoice: while a draft, the head and the lines change; issued, it takes payments or is cancelled by a credit note.</summary>
[RequirePermission(InvoicingModule.Permissions.Read)]
public sealed class DetailsModel(InvoicingService invoicing, IPlatformContext platform, IRecordLinks links, ICustomFields customFields) : PageModelBase
{
    public sealed class HeadModel
    {
        [Display(Name = "Rechnungsdatum")]
        public DateOnly? InvoiceDate { get; set; }

        [Display(Name = "Leistungsdatum")]
        public DateOnly? ServiceDate { get; set; }

        [Display(Name = "Fällig am")]
        public DateOnly? DueDate { get; set; }

        [Display(Name = "Referenz des Kunden")]
        public string? CustomerReference { get; set; }

        [Display(Name = "Einleitung")]
        public string? Introduction { get; set; }

        [Display(Name = "Zahlungsbedingungen")]
        public string? Terms { get; set; }

        [Display(Name = "Bemerkungen")]
        public string? Remarks { get; set; }
    }

    public sealed class LineModel
    {
        [Display(Name = "Artikel")]
        public long? ProductId { get; set; }

        [Display(Name = "Text")]
        public string? Description { get; set; }

        [Display(Name = "Menge")]
        public decimal? Quantity { get; set; } = 1m;

        [Display(Name = "Einzelpreis netto")]
        public decimal? UnitPrice { get; set; }

        [Display(Name = "Rabatt %")]
        public decimal? DiscountPercent { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public HeadModel Header { get; set; } = new();

    [BindProperty]
    public LineModel Line { get; set; } = new();

    [BindProperty]
    public decimal? Amount { get; set; }

    [BindProperty]
    public DateOnly? PaymentDate { get; set; }

    [BindProperty]
    public string? Method { get; set; }

    [BindProperty]
    public string? Reference { get; set; }

    public Invoice Invoice { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public CustomFieldForm CustomForm { get; private set; } = new(InvoicingModule.Records.Invoice, []);

    public IReadOnlyList<VatAmount> Vat { get; private set; } = [];

    public List<SelectListItem> Products { get; private set; } = [];

    public string? Error { get; private set; }

    public DateOnly Today => invoicing.Today;

    public bool IsDraft => Invoice.Status == InvoiceStatus.Draft;

    public bool CanWrite => platform.Has(InvoicingModule.Permissions.Write) && IsDraft;

    public bool CanIssue => platform.Has(InvoicingModule.Permissions.Issue);

    public bool CanPay => platform.Has(InvoicingModule.Permissions.Payments) && Invoice is { Kind: InvoiceKind.Invoice, Status: InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid };

    public string? CustomerHref => links.Href("crm.customer", Invoice.CustomerId);

    public string? OrderHref => links.Href("sales.order", Invoice.OrderId);

    public string Money(decimal amount) => Fmt.Money(amount, Invoice.Currency);

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostHeadAsync()
    {
        if (!platform.Has(InvoicingModule.Permissions.Write))
        {
            return Forbid();
        }

        var result = await invoicing.UpdateAsync(Id, new InvoiceInput
        {
            InvoiceDate = Header.InvoiceDate, ServiceDate = Header.ServiceDate, DueDate = Header.DueDate, CustomerReference = Header.CustomerReference,
            Introduction = Header.Introduction, Terms = Header.Terms, Remarks = Header.Remarks, CustomPost = CustomFieldPost.Read(Request.Form),
        }, HttpContext.RequestAborted);
        return await DoneAsync(result.Succeeded ? null : result.Errors.Values.First(), "Gespeichert.", keepHead: true);
    }

    public async Task<IActionResult> OnPostLineAsync()
    {
        if (!platform.Has(InvoicingModule.Permissions.Write))
        {
            return Forbid();
        }

        var result = await invoicing.AddLineAsync(Id, new InvoiceLineInput
        {
            ProductId = Line.ProductId is > 0 ? Line.ProductId : null, Description = Line.Description, Quantity = Line.Quantity, UnitPrice = Line.UnitPrice, DiscountPercent = Line.DiscountPercent,
        }, HttpContext.RequestAborted);
        if (!result.Succeeded && !result.Errors.ContainsKey(string.Empty))
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field == "Status" ? string.Empty : "Line." + field, message);
            }

            return await LoadAsync() ? Page() : NotFound();
        }

        return result.Succeeded ? Redirect($"/invoicing/Details?id={Id}#lines") : NotFound();
    }

    public async Task<IActionResult> OnPostRemoveLineAsync(long lineId)
    {
        if (!platform.Has(InvoicingModule.Permissions.Write))
        {
            return Forbid();
        }

        return await DoneAsync(await invoicing.RemoveLineAsync(Id, lineId, HttpContext.RequestAborted), "Die Position ist entfernt.");
    }

    public async Task<IActionResult> OnPostIssueAsync()
    {
        if (!CanIssue)
        {
            return Forbid();
        }

        var result = await invoicing.IssueAsync(Id, HttpContext.RequestAborted);
        return await DoneAsync(result.Succeeded ? null : result.Errors.Values.First(), result.Succeeded ? $"Rechnung {result.Value!.Number} ist ausgestellt." : null);
    }

    public async Task<IActionResult> OnPostPaymentAsync()
    {
        if (!platform.Has(InvoicingModule.Permissions.Payments))
        {
            return Forbid();
        }

        var result = await invoicing.AddPaymentAsync(Id, new PaymentInput(Amount ?? 0, PaymentDate, Method, Reference), HttpContext.RequestAborted);
        return await DoneAsync(result.Succeeded ? null : result.Errors.Values.First(), "Die Zahlung ist gebucht.");
    }

    public async Task<IActionResult> OnPostCancelAsync()
    {
        if (!CanIssue)
        {
            return Forbid();
        }

        var result = await invoicing.CancelAsync(Id, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            return await DoneAsync(result.Errors.Values.First(), null);
        }

        Flash($"Die Rechnung ist storniert; Gutschrift {result.Value!.Number}.");
        return Redirect($"/invoicing/Details?id={result.Value.Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!platform.Has(InvoicingModule.Permissions.Write))
        {
            return Forbid();
        }

        if (await invoicing.DeleteDraftAsync(Id, HttpContext.RequestAborted) is { } error)
        {
            return await DoneAsync(error, null);
        }

        Flash("Der Entwurf ist gelöscht.");
        return Redirect("/invoicing");
    }

    private async Task<IActionResult> DoneAsync(string? error, string? success, bool keepHead = false)
    {
        if (error is null)
        {
            Flash(success!);
            return Redirect($"/invoicing/Details?id={Id}");
        }

        Error = error;
        return await LoadAsync(keepHead) ? Page() : NotFound();
    }

    private async Task<bool> LoadAsync(bool keepHead = false)
    {
        if (await invoicing.FindAsync(Id, HttpContext.RequestAborted) is not { } invoice)
        {
            return false;
        }

        Invoice = invoice;
        CustomValues = await customFields.DisplayAsync(InvoicingModule.Records.Invoice, invoice.CustomValues, HttpContext.RequestAborted);
        CustomForm = await customFields.FormAsync(InvoicingModule.Records.Invoice, invoice.CustomValues, null, null, HttpContext.RequestAborted);
        Vat = InvoicingService.VatGroups(invoice.Lines);
        if (!keepHead)
        {
            Header = new HeadModel
            {
                InvoiceDate = invoice.InvoiceDate, ServiceDate = invoice.ServiceDate, DueDate = invoice.DueDate, CustomerReference = invoice.CustomerReference,
                Introduction = invoice.Introduction, Terms = invoice.Terms, Remarks = invoice.Remarks,
            };
        }

        Amount ??= InvoicingService.Open(invoice);
        if (IsDraft)
        {
            Products = [.. (await invoicing.ProductsAsync(HttpContext.RequestAborted)).Select(p => new SelectListItem(
                $"{p.Name} ({p.Number}){(p.SalesPrice is { } price ? " · " + Fmt.Money(price, invoice.Currency) : "")}", p.ProductId.ToString(CultureInfo.InvariantCulture)))];
        }

        var title = $"{Labels.Of(invoice.Kind)} {invoice.Number ?? "(Entwurf)"}";
        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/invoicing";
        Head(title, invoice.CustomerName, ("Finanzen", null), ("Rechnungen", "/invoicing"), (invoice.Number ?? "Entwurf", null));
        return true;
    }
}
