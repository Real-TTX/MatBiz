using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Suppliers.Data;
using MatBiz.Modules.Suppliers.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Suppliers.Pages;

/// <summary>Creates and changes a supplier. The block reason appears only when the status is "Gesperrt".</summary>
[RequirePermission(SuppliersModule.Permissions.Write)]
public sealed class EditModel(SupplierService suppliers, IPlatformContext platform) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Status")]
        public SupplierStatus Status { get; set; } = SupplierStatus.Active;

        [Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Display(Name = "Ansprechpartner")]
        public string? ContactName { get; set; }

        [Display(Name = "E-Mail")]
        public string? Email { get; set; }

        [Display(Name = "Telefon")]
        public string? Phone { get; set; }

        [Display(Name = "Webseite")]
        public string? Website { get; set; }

        [Display(Name = "Straße und Hausnummer")]
        public string? Street { get; set; }

        [Display(Name = "PLZ")]
        public string? PostalCode { get; set; }

        [Display(Name = "Ort")]
        public string? City { get; set; }

        [Display(Name = "Land")]
        public string? Country { get; set; }

        [Display(Name = "USt-IdNr.")]
        public string? VatId { get; set; }

        [Display(Name = "Unsere Kundennummer")]
        public string? CustomerAccount { get; set; }

        [Display(Name = "Zahlungsziel (Tage)")]
        public int? PaymentTermDays { get; set; }

        [Display(Name = "Grund der Sperre")]
        public string? BlockReason { get; set; }

        [Display(Name = "Schlagwörter")]
        public string? Tags { get; set; }

        [Display(Name = "Bemerkungen")]
        public string? Remarks { get; set; }

        public SupplierInput ToInput() => new()
        {
            Status = Status,
            Name = Name,
            ContactName = ContactName,
            Email = Email,
            Phone = Phone,
            Website = Website,
            Street = Street,
            PostalCode = PostalCode,
            City = City,
            Country = Country,
            VatId = VatId,
            CustomerAccount = CustomerAccount,
            PaymentTermDays = PaymentTermDays,
            BlockReason = BlockReason,
            Tags = (Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Remarks = Remarks,
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public Supplier? Supplier { get; private set; }

    public bool CanDelete => platform.Has(SuppliersModule.Permissions.Delete);

    public List<SelectListItem> Statuses { get; } = Options.Of<SupplierStatus>(Labels.Of);

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is not null)
        {
            Supplier = await suppliers.FindAsync(Id.Value);
            if (Supplier is null)
            {
                return NotFound();
            }

            var s = Supplier;
            Input = new InputModel
            {
                Status = s.Status, Name = s.Name, ContactName = s.ContactName, Email = s.Email, Phone = s.Phone, Website = s.Website, Street = s.Street,
                PostalCode = s.PostalCode, City = s.City, Country = s.Country, VatId = s.VatId, CustomerAccount = s.CustomerAccount,
                PaymentTermDays = s.PaymentTermDays, BlockReason = s.BlockReason, Tags = string.Join(", ", s.Tags), Remarks = s.Remarks,
            };
        }
        else
        {
            Input.Country = suppliers.DefaultCountry;
            Input.PaymentTermDays = suppliers.DefaultPaymentTermDays;
        }

        Prepare();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var result = Id is { } id
            ? await suppliers.UpdateAsync(id, Input.ToInput(), HttpContext.RequestAborted)
            : await suppliers.CreateAsync(Input.ToInput(), HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.Length == 0 ? string.Empty : "Input." + field, message);
            }

            Supplier = Id is null ? null : await suppliers.FindAsync(Id.Value);
            Prepare();
            return Page();
        }

        Flash(Id is null ? $"{result.Value!.Name} ist angelegt ({result.Value.Number})." : $"{result.Value!.Name} ist gespeichert.");
        return Redirect($"/suppliers/Details?id={result.Value.Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanDelete)
        {
            return Forbid();
        }

        if (Id is { } id && await suppliers.DeleteAsync(id, HttpContext.RequestAborted))
        {
            Flash("Der Lieferant ist gelöscht.");
        }

        return Redirect("/suppliers");
    }

    private void Prepare()
    {
        var title = Supplier is null ? "Neuer Lieferant" : Supplier.Name;
        Head(title, Supplier?.Number ?? "Die Lieferantennummer wird beim Speichern vergeben.", ("Einkauf", null), ("Lieferanten", "/suppliers"), (title, null));
    }
}
