using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Sales.Data;
using MatBiz.Modules.Sales.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Sales.Pages;

/// <summary>A quote or an order: the head, the lines (added and removed while it can be changed), the totals per VAT rate, the next steps.</summary>
[RequirePermission(SalesModule.Permissions.Read)]
public sealed class DetailsModel(SalesService sales, IPlatformContext platform, IRecordLinks links, ICustomFields customFields) : PageModelBase
{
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
    public LineModel Line { get; set; } = new();

    [BindProperty]
    public string? Reason { get; set; }

    public SalesDocument Document { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public IReadOnlyList<VatGroup> Vat { get; private set; } = [];

    public List<SelectListItem> Products { get; private set; } = [];

    public SalesDocument? Source { get; private set; }

    public List<SalesDocument> Orders { get; private set; } = [];

    public string? CustomerHref => links.Href("crm.customer", Document.CustomerId);

    public bool CanWrite => platform.Has(SalesModule.Permissions.Write);

    public bool Editable => CanWrite && SalesService.IsEditable(Document);

    public string Money(decimal amount) => Fmt.Money(amount, Document.Currency);

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostLineAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var input = new LineInput
        {
            ProductId = Line.ProductId is > 0 ? Line.ProductId : null, Description = Line.Description, Quantity = Line.Quantity, UnitPrice = Line.UnitPrice,
            DiscountPercent = Line.DiscountPercent,
        };
        var result = await sales.SaveLineAsync(Id, null, input, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty) || !await LoadAsync())
            {
                return NotFound();
            }

            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field == "Status" ? string.Empty : "Line." + field, message);
            }

            return Page();
        }

        return Redirect($"/sales/Details?id={Id}#lines");
    }

    public async Task<IActionResult> OnPostRemoveLineAsync(long lineId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        if (await sales.RemoveLineAsync(Id, lineId, HttpContext.RequestAborted) is { } error)
        {
            Flash(error);
        }

        return Redirect($"/sales/Details?id={Id}#lines");
    }

    public async Task<IActionResult> OnPostStatusAsync(SalesStatus status)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = await sales.SetStatusAsync(Id, status, Reason, HttpContext.RequestAborted);
        Flash(result.Succeeded ? $"Status: {Labels.Of(status)}." : result.Errors.Values.First());
        return Redirect($"/sales/Details?id={Id}");
    }

    public async Task<IActionResult> OnPostOrderAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = await sales.CreateOrderAsync(Id, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Flash(result.Errors.Values.First());
            return Redirect($"/sales/Details?id={Id}");
        }

        Flash($"Auftrag {result.Value!.Number} ist angelegt.");
        return Redirect($"/sales/Details?id={result.Value.Id}");
    }

    private async Task<bool> LoadAsync()
    {
        if (await sales.FindAsync(Id, HttpContext.RequestAborted) is not { } document)
        {
            return false;
        }

        Document = document;
        CustomValues = await customFields.DisplayAsync(SalesModule.Records.Document, document.CustomValues, HttpContext.RequestAborted);
        Vat = SalesService.VatGroups(document.Lines);
        if (document.SourceId is { } source)
        {
            Source = await sales.FindAsync(source, HttpContext.RequestAborted);
        }

        if (document.Kind == SalesKind.Quote)
        {
            Orders = [.. sales.Query().Where(d => d.SourceId == document.Id && d.Kind == SalesKind.Order).OrderBy(d => d.Id)];
        }

        Products = [.. (await sales.ProductsAsync(HttpContext.RequestAborted)).Select(p => new SelectListItem(
            $"{p.Name} ({p.Number}){(p.SalesPrice is { } price ? " · " + Fmt.Money(price, document.Currency) : "")}", p.ProductId.ToString(CultureInfo.InvariantCulture)))];
        var list = document.Kind == SalesKind.Quote ? "Angebote" : "Aufträge";
        var title = $"{Labels.Of(document.Kind)} {document.Number}";
        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/sales?art=" + document.Kind;
        Head(title, document.CustomerName, ("Vertrieb & Kunden", null), (list, "/sales?art=" + document.Kind), (document.Number, null));
        return true;
    }
}
