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

/// <summary>The head of a quote or an order: customer, dates, reference, texts. The lines are added on the details page.</summary>
[RequirePermission(SalesModule.Permissions.Write)]
public sealed class EditModel(SalesService sales, IPlatformContext platform, ICustomFields customFields) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Kunde")]
        public long CustomerId { get; set; }

        [Display(Name = "Datum")]
        public DateOnly? DocumentDate { get; set; }

        [Display(Name = "Gültig bis")]
        public DateOnly? ValidUntil { get; set; }

        [Display(Name = "Liefertermin")]
        public DateOnly? DeliveryDate { get; set; }

        [Display(Name = "Referenz des Kunden")]
        public string? CustomerReference { get; set; }

        [Display(Name = "Einleitung")]
        public string? Introduction { get; set; }

        [Display(Name = "Zahlungsbedingungen")]
        public string? Terms { get; set; }

        [Display(Name = "Bemerkungen")]
        public string? Remarks { get; set; }

        [Display(Name = "Ansprechpartner")]
        public string? ContactName { get; set; }

        public DocumentInput ToInput() => new()
        {
            CustomerId = CustomerId, DocumentDate = DocumentDate, ValidUntil = ValidUntil, DeliveryDate = DeliveryDate, CustomerReference = CustomerReference,
            Introduction = Introduction, Terms = Terms, Remarks = Remarks, ContactName = ContactName,
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Art { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public SalesDocument? Document { get; private set; }

    /// <summary>The contacts of the customer of the document (suggestions for the contact person).</summary>
    public List<SalesService.ContactRef> Contacts { get; private set; } = [];

    public SalesKind Kind => Document?.Kind ?? (Art == "Order" ? SalesKind.Order : SalesKind.Quote);

    public bool CanDelete => platform.Has(SalesModule.Permissions.Delete);

    public List<SelectListItem> Customers { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(long? customerId)
    {
        if (Id is { } id)
        {
            Document = await sales.FindAsync(id);
            if (Document is null)
            {
                return NotFound();
            }

            if (!SalesService.IsEditable(Document))
            {
                return Redirect($"/sales/Details?id={id}");
            }

            var d = Document;
            Input = new InputModel
            {
                CustomerId = d.CustomerId, DocumentDate = d.DocumentDate, ValidUntil = d.ValidUntil, DeliveryDate = d.DeliveryDate, CustomerReference = d.CustomerReference,
                Introduction = d.Introduction, Terms = d.Terms, Remarks = d.Remarks, ContactName = d.ContactName,
            };
        }
        else
        {
            Input.CustomerId = customerId ?? 0;
            Input.DocumentDate = sales.Today;
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (Id is { } existing)
        {
            Document = await sales.FindAsync(existing);
        }

        var posted = CustomFieldPost.Read(Request.Form);

        // The contact field is on the form of a saved document only: there an empty field removes the contact, a new document keeps the main contact.
        var result = Id is { } id
            ? await sales.UpdateAsync(id, Input.ToInput() with { ContactName = Input.ContactName ?? "", CustomPost = posted }, HttpContext.RequestAborted)
            : await sales.CreateAsync(Kind, Input.ToInput() with { CustomPost = posted }, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty))
            {
                return NotFound();
            }

            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) ? field : "Input." + field, message);
            }

            await PrepareAsync();
            return Page();
        }

        Flash(Id is null ? $"{Labels.Of(result.Value!.Kind)} {result.Value.Number} ist angelegt. Jetzt die Positionen." : "Gespeichert.");
        return Redirect($"/sales/Details?id={result.Value!.Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanDelete)
        {
            return Forbid();
        }

        var kind = Kind;
        if (Id is { } id && await sales.DeleteAsync(id, HttpContext.RequestAborted) is { } error)
        {
            Flash(error);
            return Redirect($"/sales/Details?id={id}");
        }

        Flash($"{Labels.Of(kind)} ist gelöscht.");
        return Redirect("/sales?art=" + kind);
    }

    public CustomFieldForm CustomForm { get; private set; } = new(SalesModule.Records.Document, []);

    private async Task PrepareAsync()
    {
        var posted = Request.HasFormContentType ? CustomFieldPost.Read(Request.Form) : null;
        var errors = ModelState.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) && e.Value is { Errors.Count: > 0 })
            .ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value!.Errors[0].ErrorMessage);
        CustomForm = await customFields.FormAsync(SalesModule.Records.Document, Document?.CustomValues, posted, errors, HttpContext.RequestAborted);
        var list = Kind == SalesKind.Quote ? "Angebote" : "Aufträge";
        var title = Document is null ? (Kind == SalesKind.Quote ? "Neues Angebot" : "Neuer Auftrag") : $"{Labels.Of(Document.Kind)} {Document.Number}";
        ViewData["ActiveHref"] = "/sales?art=" + Kind;
        Head(title, Document?.CustomerName ?? "Die Nummer wird beim Speichern vergeben.", ("Vertrieb & Kunden", null), (list, "/sales?art=" + Kind), (title, null));
        var customers = await sales.CustomersAsync(HttpContext.RequestAborted);
        Customers = [.. customers.Select(c => new SelectListItem($"{c.Name} ({c.Number})", c.CustomerId.ToString(CultureInfo.InvariantCulture)))];
        Contacts = [.. SalesService.ContactsOf(customers.FirstOrDefault(c => c.CustomerId == (Document?.CustomerId ?? Input.CustomerId)))];
    }
}
