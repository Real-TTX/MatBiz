using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Fields;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Fields;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Contacts.Pages;

/// <summary>
/// The form of a contact (<c>/contacts/Edit</c>): new (without id; <c>?kind=person</c> for a person, <c>?role=supplier</c> for a supplier), change,
/// delete (or lock, when a retained document names it). The page asks the services and shows what the rules say at their fields.
/// </summary>
[RequireRight(ContactsModule.Read)]
public sealed class EditModel(ContactService contacts, ILookups lookups, ICustomFields fields, IContactReader reader, IBizHost host) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The name the contact had when the form was shown (the heading).</summary>
    [BindProperty]
    public string? Shown { get; set; }

    [BindProperty(SupportsGet = true)]
    public ContactKind Kind { get; set; } = ContactKind.Company;

    [BindProperty]
    public ContactStatus Status { get; set; } = ContactStatus.Active;

    [BindProperty]
    public bool IsCustomer { get; set; }

    [BindProperty]
    public bool IsSupplier { get; set; }

    [BindProperty]
    public string? Number { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Addition { get; set; }

    [BindProperty]
    public string? Salutation { get; set; }

    [BindProperty]
    public string? PersonTitle { get; set; }

    [BindProperty]
    public string? FirstName { get; set; }

    [BindProperty]
    public string? LastName { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Phone { get; set; }

    [BindProperty]
    public string? Mobile { get; set; }

    [BindProperty]
    public string? Website { get; set; }

    [BindProperty]
    public string? Street { get; set; }

    [BindProperty]
    public string? PostalCode { get; set; }

    [BindProperty]
    public string? City { get; set; }

    [BindProperty]
    public string? Country { get; set; }

    [BindProperty]
    public string? Language { get; set; }

    [BindProperty]
    public bool IsBusiness { get; set; }

    [BindProperty]
    public string? VatId { get; set; }

    [BindProperty]
    public string? TaxNumber { get; set; }

    [BindProperty]
    public string? BuyerReference { get; set; }

    [BindProperty]
    public string? InvoiceEmail { get; set; }

    [BindProperty]
    public string? Iban { get; set; }

    [BindProperty]
    public string? Bic { get; set; }

    [BindProperty]
    public int? PaymentTermDays { get; set; }

    [BindProperty]
    public string? TaxCase { get; set; }

    [BindProperty]
    public string? PriceGroup { get; set; }

    [BindProperty]
    public string? Industry { get; set; }

    [BindProperty]
    public string? Group { get; set; }

    [BindProperty]
    public string? Source { get; set; }

    [BindProperty]
    public Guid? ParentId { get; set; }

    [BindProperty]
    public string? Tags { get; set; }

    [BindProperty]
    public string? Remarks { get; set; }

    /// <summary>The name of the parent company (the picker shows it).</summary>
    public string? ParentName { get; private set; }

    /// <summary>The number a new contact would get.</summary>
    public string? NextNumber { get; private set; }

    public IReadOnlyList<Choice> Salutations { get; private set; } = [];

    public IReadOnlyList<Choice> Industries { get; private set; } = [];

    public IReadOnlyList<Choice> Groups { get; private set; } = [];

    /// <summary>The same list as <see cref="Groups"/>: the prices of items name its keys.</summary>
    public IReadOnlyList<Choice> PriceGroups { get; private set; } = [];

    public IReadOnlyList<Choice> Sources { get; private set; } = [];

    public IReadOnlyList<Choice> TaxCases { get; private set; } = [];

    public CustomFieldFormDto? Custom { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? role, CancellationToken ct)
    {
        if (Id is { } id)
        {
            if (await contacts.GetAsync(id, ct) is not { } c)
            {
                return NotFound();
            }

            if (c.Status == ContactStatus.Locked)
            {
                return Redirect("/contacts/Details?id=" + id);
            }

            Fill(c);
            await LoadAsync(c.CustomFields?.GetRawText(), null, ct);
            return Page();
        }

        if (!host.Actor.Has(ContactsModule.Write))
        {
            return Forbid();
        }

        IsCustomer = role != ContactQuery.Supplier;
        IsSupplier = role == ContactQuery.Supplier;
        IsBusiness = Kind == ContactKind.Company;
        Country = contacts.DefaultCountry;
        await LoadAsync(null, null, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var posted = CustomFieldForm.Read(Request.Form);
        ContactDto saved;
        try
        {
            var input = Input(posted);
            saved = Id is { } id ? await contacts.UpdateAsync(id, input, Revision, ct) : await contacts.CreateAsync(input, ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(null, posted, ct);
            return Page();
        }

        Flash(Text.T(Id is null ? "contacts.Created" : "contacts.Saved", saved.Number)
              + (saved.Warnings.Contains(ContactService.DuplicateSuspected) ? " " + Text.T("contacts.Warning.Duplicate") : string.Empty));
        return Redirect("/contacts/Details?id=" + saved.Id);
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        ContactRemoval removal;
        try
        {
            removal = await contacts.DeleteAsync(id, Revision, ct);
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(null, CustomFieldForm.Read(Request.Form), ct);
            return Page();
        }

        if (removal == ContactRemoval.Locked)
        {
            Flash(Text.T("contacts.LockedInstead"));
            return Redirect("/contacts/Details?id=" + id);
        }

        Flash(Text.T("contacts.Deleted"));
        return Redirect("/contacts");
    }

    private ContactInput Input(IReadOnlyDictionary<string, string[]> posted) => new()
    {
        Kind = Kind,
        Status = Status,
        IsCustomer = IsCustomer,
        IsSupplier = IsSupplier,
        Number = Id is null ? Number : null,
        Name = Name,
        Addition = Addition,
        Salutation = Salutation,
        Title = PersonTitle,
        FirstName = FirstName,
        LastName = LastName,
        Email = Email,
        Phone = Phone,
        Mobile = Mobile,
        Website = Website,
        Street = Street,
        PostalCode = PostalCode,
        City = City,
        Country = Country,
        Language = Language,
        IsBusiness = IsBusiness,
        VatId = VatId,
        TaxNumber = TaxNumber,
        BuyerReference = BuyerReference,
        InvoiceEmail = InvoiceEmail,
        Iban = Iban,
        Bic = Bic,
        PaymentTermDays = PaymentTermDays,
        TaxCase = TaxCase,
        PriceGroup = PriceGroup,
        Industry = Industry,
        Group = Group,
        Source = Source,
        ParentId = ParentId,
        Tags = (Tags ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
        Remarks = Remarks,
        CustomPost = posted,
    };

    private void Fill(ContactDto c)
    {
        (Revision, Shown, Kind, Status, IsCustomer, IsSupplier, Number) = (c.Revision, c.Name, c.Kind, c.Status, c.IsCustomer, c.IsSupplier, c.Number);
        (Name, Addition, Salutation, PersonTitle, FirstName, LastName) = (c.Kind == ContactKind.Company ? c.Name : null, c.Addition, c.Salutation, c.Title, c.FirstName, c.LastName);
        (Email, Phone, Mobile, Website) = (c.Email, c.Phone, c.Mobile, c.Website);
        (Street, PostalCode, City, Country, Language) = (c.Street, c.PostalCode, c.City, c.Country, c.Language);
        (IsBusiness, VatId, TaxNumber, BuyerReference, InvoiceEmail) = (c.IsBusiness, c.VatId, c.TaxNumber, c.BuyerReference, c.InvoiceEmail);
        (Iban, Bic, PaymentTermDays, TaxCase, PriceGroup) = (c.Iban is null ? null : Domain.Companies.Iban.Format(c.Iban), c.Bic, c.PaymentTermDays, c.TaxCase, c.PriceGroup);
        (Industry, Group, Source, ParentId, Tags, Remarks) = (c.Industry, c.Group, c.Source, c.ParentId, string.Join(", ", c.Tags), c.Remarks);
    }

    /// <summary>The choices of the form, the custom fields (with what was posted) and the number a new contact gets.</summary>
    private async Task LoadAsync(string? json, IReadOnlyDictionary<string, string[]>? posted, CancellationToken ct)
    {
        Salutations = await ChoicesAsync(ContactsModule.SalutationList, Salutation, ct);
        Industries = await ChoicesAsync(ContactsModule.IndustryList, Industry, ct);
        Groups = await ChoicesAsync(ContactsModule.GroupList, Group, ct);
        PriceGroups = await ChoicesAsync(ContactsModule.GroupList, PriceGroup, ct);
        Sources = await ChoicesAsync(ContactsModule.SourceList, Source, ct);
        var language = host.Actor.Language;
        TaxCases = [new Choice(string.Empty, Text.T("contacts.None")), .. TaxProfiles.Germany.Cases
            .Where(c => c.Direction == TaxDirection.Output || c.Key == TaxCase)
            .Select(c => new Choice(c.Key, TaxTexts.Get(TaxTexts.CaseName(c.Key), language)))];
        ParentName = ParentId is { } parent ? (await reader.FindAsync(parent, ct))?.Name : null;
        if (Id is null)
        {
            try
            {
                NextNumber = await contacts.PeekNumberAsync(ct);
            }
            catch (BizException)
            {
                NextNumber = null;
            }
        }

        if (Id is { } id && json is null && posted is null)
        {
            json = (await contacts.GetAsync(id, ct))?.CustomFields?.GetRawText();
        }

        Custom = await fields.FormAsync(ContactsModule.ContactType, json, posted, null, ct);
    }

    /// <summary>The active values of a list (and the current one, even when it is switched off), after an empty choice.</summary>
    private async Task<IReadOnlyList<Choice>> ChoicesAsync(string list, string? current, CancellationToken ct) =>
        [
            new Choice(string.Empty, Text.T("contacts.None")),
            .. (await lookups.ValuesAsync(list, includeInactive: true, ct)).Where(v => v.Active || v.Key == current).Select(v => new Choice(v.Key, v.Label)),
        ];
}
