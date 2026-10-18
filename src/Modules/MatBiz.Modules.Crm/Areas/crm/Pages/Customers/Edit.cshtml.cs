using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Crm.Data;
using MatBiz.Modules.Crm.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Crm.Pages.Customers;

/// <summary>Creates and changes a customer (a page of its own, never inline). Dependent fields appear only when they are needed.</summary>
[RequirePermission(CrmModule.Permissions.Write)]
public sealed class EditModel(CustomerService customers, IPlatformContext platform, IUserDirectory users, ICustomFields customFields, ILookups lookups) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Art")]
        public CustomerKind Kind { get; set; } = CustomerKind.Company;

        [Display(Name = "Status")]
        public CustomerStatus Status { get; set; } = CustomerStatus.Active;

        [Display(Name = "Name")]
        public string Name { get; set; } = "";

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

        [Display(Name = "Kreditlimit (EUR)")]
        public decimal? CreditLimit { get; set; }

        [Display(Name = "Betreut von")]
        public long? OwnerUserId { get; set; }

        [Display(Name = "Schlagwörter")]
        public string? Tags { get; set; }

        [Display(Name = "Bemerkungen")]
        public string? Remarks { get; set; }

        public long? ParentId { get; set; }

        public string? ParentLabel { get; set; }

        [Display(Name = "Branche")]
        public string? Industry { get; set; }

        [Display(Name = "Kundengruppe")]
        public string? Group { get; set; }

        public CustomerInput ToInput() => new()
        {
            Kind = Kind,
            Status = Status,
            Name = Name,
            Email = Email,
            Phone = Phone,
            Website = Website,
            Street = Street,
            PostalCode = PostalCode,
            City = City,
            Country = Country,
            VatId = VatId,
            CreditLimit = CreditLimit,
            OwnerUserId = OwnerUserId,
            Tags = (Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Remarks = Remarks,
            ParentId = ParentId,
            Industry = Industry,
            Group = Group,
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public Customer? Customer { get; private set; }

    public bool UsesCreditLimit => customers.UsesCreditLimit;

    public bool CanDelete => platform.Has(CrmModule.Permissions.Delete);

    public string? ParentError => ModelState.TryGetValue("Input.ParentId", out var entry) && entry.Errors.Count > 0 ? entry.Errors[0].ErrorMessage : null;

    public List<SelectListItem> Owners { get; private set; } = [];

    public CustomFieldForm CustomForm { get; private set; } = new(CrmModule.Records.Customer, []);

    public List<SelectListItem> Industries { get; private set; } = [];

    public List<SelectListItem> Groups { get; private set; } = [];

    public List<SelectListItem> Kinds { get; } = Options.Of<CustomerKind>(Labels.Of);

    public List<SelectListItem> Statuses { get; } = Options.Of<CustomerStatus>(Labels.Of);

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is not null)
        {
            Customer = await customers.FindAsync(Id.Value);
            if (Customer is null)
            {
                return NotFound();
            }

            var c = Customer;
            Input = new InputModel
            {
                Kind = c.Kind, Status = c.Status, Name = c.Name, Email = c.Email, Phone = c.Phone, Website = c.Website, Street = c.Street,
                PostalCode = c.PostalCode, City = c.City, Country = c.Country, VatId = c.VatId, CreditLimit = c.CreditLimit, OwnerUserId = c.OwnerUserId,
                Tags = string.Join(", ", c.Tags), Remarks = c.Remarks, ParentId = c.ParentId, ParentLabel = c.Parent?.Name, Industry = c.Industry, Group = c.Group,
            };
        }
        else
        {
            Input.Country = customers.DefaultCountry;
            Input.CreditLimit = customers.DefaultCreditLimit;
            Input.OwnerUserId = platform.UserId;
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var posted = CustomFieldPost.Read(Request.Form);
        var input = Input.ToInput() with { CustomPost = posted };
        var result = Id is { } id
            ? await customers.UpdateAsync(id, input, HttpContext.RequestAborted)
            : await customers.CreateAsync(input, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.Length == 0 ? string.Empty : field.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) ? field : "Input." + field, message);
            }

            Customer = Id is null ? null : await customers.FindAsync(Id.Value);
            await PrepareAsync(posted, result.Errors.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal))
                .ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value));
            return Page();
        }

        Flash(Id is null ? $"{result.Value!.Name} ist angelegt ({result.Value.Number})." : $"{result.Value!.Name} ist gespeichert.");
        return Redirect($"/crm/Customers/Details?id={result.Value.Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanDelete)
        {
            return Forbid();
        }

        if (Id is { } id && await customers.DeleteAsync(id, HttpContext.RequestAborted))
        {
            Flash("Der Kunde ist gelöscht.");
        }

        return Redirect("/crm/Customers");
    }

    /// <summary>The active values of a list, plus the current one when it was switched off.</summary>
    private async Task<List<SelectListItem>> ChoicesAsync(string list, string? current)
        => [.. (await lookups.ValuesAsync(list, true, HttpContext.RequestAborted)).Where(v => v.Active || v.Key == current).Select(v => new SelectListItem(v.Label, v.Key))];

    private async Task PrepareAsync(IReadOnlyDictionary<string, string[]>? posted = null, IReadOnlyDictionary<string, string>? customErrors = null)
    {
        CustomForm = await customFields.FormAsync(CrmModule.Records.Customer, Customer?.CustomValues, posted, customErrors, HttpContext.RequestAborted);
        Industries = await ChoicesAsync(CrmModule.Lists.Industry, Input.Industry);
        Groups = await ChoicesAsync(CrmModule.Lists.Group, Input.Group);
        var title = Customer is null ? "Neuer Kunde" : Customer.Name;
        Head(title, Customer?.Number ?? "Die Kundennummer wird beim Speichern vergeben.",
            ("Vertrieb & Kunden", null), ("Kunden", "/crm/Customers"), (title, null));
        Owners = [.. (await users.MembersAsync(HttpContext.RequestAborted)).Select(u => new SelectListItem(u.Name, u.Id.ToString(CultureInfo.InvariantCulture)))];
    }
}
