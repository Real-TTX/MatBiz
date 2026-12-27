using System.Linq.Expressions;
using MatBiz.Contacts.Data;
using MatBiz.Contacts.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Contacts.Business;

/// <summary>
/// The business layer of contacts (port of generation 2's <c>CustomerService</c>): list, read, create, change, delete. One contact is a
/// company or a person and may be customer and supplier at once. Every change checks the right <see cref="ContactsModule.Write"/>, the fields
/// (<see cref="ContactRules"/>), the value lists, the custom fields and the parent company, takes the number from the range
/// <see cref="ContactsModule.NumberRange"/> (or a chosen one that is free) and publishes its event in the same transaction. A contact that a
/// document within its retention period names is locked instead of deleted (<see cref="IContactUsage"/>).
/// </summary>
public sealed class ContactService
{
    /// <summary>The id of the list of contacts (saved views are kept under it).</summary>
    public const string ListId = "contacts.contacts";

    /// <summary>The code of the warning of a second contact with the same VAT id, or the same name and postal code.</summary>
    public const string DuplicateSuspected = "duplicate_suspected";

    /// <summary>The years a document is kept after the end of its year while the module <c>tax</c> (S-03) does not say otherwise.</summary>
    public const int RetentionYears = 8;

    private readonly IBizHost _host;
    private readonly ContactsDbContext _db;
    private readonly INumbers _numbers;
    private readonly ICustomFields _fields;
    private readonly ILookups _lookups;
    private readonly IModuleSettings<ContactsModule> _settings;
    private readonly IEnumerable<IContactUsage> _usages;
    private readonly ITaxProfiles _taxes;
    private readonly ICompanyReader _companies;
    private readonly ICompanyClock _clock;
    private readonly Func<IRetention> _retention;

    // the context is internal, so the constructor is too: the module registers a factory (ContactsModule.ConfigureServices)
    internal ContactService(
        IBizHost host,
        ContactsDbContext db,
        INumbers numbers,
        ICustomFields fields,
        ILookups lookups,
        IModuleSettings<ContactsModule> settings,
        IEnumerable<IContactUsage> usages,
        ITaxProfiles taxes,
        ICompanyReader companies,
        ICompanyClock clock,
        Func<IRetention> retention)
    {
        _host = host;
        _db = db;
        _numbers = numbers;
        _fields = fields;
        _lookups = lookups;
        _settings = settings;
        _usages = usages;
        _taxes = taxes;
        _companies = companies;
        _clock = clock;
        _retention = retention;
    }

    /// <summary>
    /// The tax cases of sales a contact may name (X-04: those of the company's country, with their names in that country), and
    /// <paramref name="current"/> when it is another one; key and name in the language of the one who acts.
    /// </summary>
    public async Task<IReadOnlyList<(string Key, string Name)>> TaxCasesAsync(string? current, CancellationToken ct = default)
    {
        var profile = await _taxes.ForCompanyAsync(ct);
        List<(string Key, string Name)> cases = [.. profile.Cases
            .Where(c => (c.Direction == TaxDirection.Output && c.Active) || c.Key == current)
            .Select(c => (c.Key, TaxTexts.Get(profile.CaseNameKey(c.Key), _host.Actor.Language)))];

        // a stored case of another country (the company changed its country) stays shown with its general name, so it can be replaced
        if (!string.IsNullOrWhiteSpace(current) && profile.Case(current) is null)
        {
            cases.Add((current, TaxTexts.Get(TaxTexts.CaseName(current), _host.Actor.Language)));
        }

        return cases;
    }

    /// <summary>What a new contact starts with (<c>GET contacts/defaults</c>).</summary>
    public async Task<ContactDefaultsDto> DefaultsAsync(CancellationToken ct = default) => new(await DefaultCountryAsync(ct));

    /// <summary>The country of a new contact (<see cref="ContactRules.DefaultCountryAsync"/>).</summary>
    public Task<string> DefaultCountryAsync(CancellationToken ct = default) => ContactRules.DefaultCountryAsync(_settings, _companies, ct);

    /// <summary>Whether a contact needs an e-mail address (<see cref="ContactsModule.RequireEmail"/>).</summary>
    public bool RequiresEmail => _settings.GetBool(ContactsModule.RequireEmail);

    // ------------------------------------------------------------------------------------------------------------- the list

    /// <summary>What the list of contacts offers, in the language of the one who acts: search, filters (role, kind, status, group, custom fields), sorts, columns.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) => (await SpecAsync(ct)).Describe(_host.Actor.Language);

    /// <summary>One page of the contacts of the company; an empty page without a company or without <see cref="ContactsModule.Read"/>.</summary>
    public async Task<PageResult<ContactListItem>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var spec = await SpecAsync(ct);
        if (_host.Actor.CompanyId is null || !_host.Actor.Has(ContactsModule.Read))
        {
            return new PageResult<ContactListItem>([], 0, 0, 1, spec.PageSize);
        }

        return await ListRunner.RunAsync(_db.Contact.AsNoTracking(), request, spec, ListItem, ct);
    }

    /// <summary>One page of the contacts of <paramref name="query"/> (the same list as <see cref="ListAsync(ListRequest, CancellationToken)"/>).</summary>
    public Task<PageResult<ContactListItem>> ListAsync(ContactQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var filters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in new[] { ("role", query.Role), ("kind", query.Kind), ("status", query.Status), ("group", query.Group) })
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                // the group is a key of the company's list as it is; role, kind and status are words of the API in small letters
                filters[name] = name == "group" ? value.Trim() : value.Trim().ToLowerInvariant();
            }
        }

        return ListAsync(new ListRequest { Search = query.Search, Filters = filters, Page = Math.Max(1, query.Page), PageSize = query.PageSize }, ct);
    }

    /// <summary>
    /// Contacts for a picker: name, number, e-mail, city or VAT id contains <paramref name="text"/>; only <see cref="ContactStatus.Lead"/> and
    /// <see cref="ContactStatus.Active"/> ones (never locked or inactive), of <paramref name="kind"/> when given, at most <paramref name="max"/>.
    /// </summary>
    public async Task<IReadOnlyList<ContactListItem>> PickAsync(string? text, ContactKind? kind = null, int max = 20, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null || !_host.Actor.Has(ContactsModule.Read))
        {
            return [];
        }

        var query = Search(_db.Contact.AsNoTracking().Where(c => c.Status == ContactStatus.Active || c.Status == ContactStatus.Lead), text);
        if (kind is { } k)
        {
            query = query.Where(c => c.Kind == k);
        }

        return await query.OrderBy(c => c.Name).ThenBy(c => c.Id).Take(Math.Clamp(max, 1, 50)).Select(ListItem).ToListAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- one contact

    /// <summary>One contact of the company (locked ones too); null when there is none with this id (or it is deleted, or of another company).</summary>
    public async Task<ContactDto?> GetAsync(Guid appId, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null || !_host.Actor.Has(ContactsModule.Read))
        {
            return null;
        }

        var contact = await _db.Contact.AsNoTracking().FirstOrDefaultAsync(c => c.AppId == appId, ct);
        return contact is null ? null : await ToDtoAsync(contact, [], await MainContactsAsync([contact.Id], ct), ct);
    }

    /// <summary>The contacts of <paramref name="ids"/> by id (<c>GET changes</c>); those missing are left out.</summary>
    public async Task<IReadOnlyList<ContactDto>> GetManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (_host.Actor.CompanyId is null || !_host.Actor.Has(ContactsModule.Read) || ids.Count == 0)
        {
            return [];
        }

        var contacts = await _db.Contact.AsNoTracking().Where(c => ids.Contains(c.AppId)).ToListAsync(ct);
        var mains = await MainContactsAsync([.. contacts.Select(c => c.Id)], ct);
        var result = new List<ContactDto>(contacts.Count);
        foreach (var contact in contacts)
        {
            result.Add(await ToDtoAsync(contact, [], mains, ct));
        }

        return result;
    }

    /// <summary>The companies whose parent is <paramref name="appId"/>, by name.</summary>
    public async Task<IReadOnlyList<ContactListItem>> ChildrenAsync(Guid appId, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null || !_host.Actor.Has(ContactsModule.Read))
        {
            return [];
        }

        var id = await _db.Contact.AsNoTracking().Where(c => c.AppId == appId).Select(c => (long?)c.Id).FirstOrDefaultAsync(ct);
        return id is null ? [] : await _db.Contact.AsNoTracking().Where(c => c.ParentId == id).OrderBy(c => c.Name).Select(ListItem).ToListAsync(ct);
    }

    /// <summary>The number a new contact would get now (the form shows it), without taking it.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<string> PeekNumberAsync(CancellationToken ct = default) =>
        await _numbers.PeekAsync(ContactsModule.NumberRange, await _clock.TodayAsync(ct), ct);

    /// <summary>
    /// Creates a contact: its number from the range (or <see cref="ContactInput.Number"/> when that is free), its id from
    /// <see cref="ContactInput.Id"/> or new, and publishes <see cref="ContactsModule.CreatedEvent"/>. <see cref="ContactDto.Warnings"/> names a
    /// suspected duplicate.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>too_long</c>, <c>invalid</c>, <c>not_in_list</c>,
    /// <c>number_taken</c>, <c>parent_*</c>.</exception>
    public async Task<ContactDto> CreateAsync(ContactInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(ContactsModule.Write);
        RequireCompany();
        var contact = new Contact { AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7() };
        await ApplyAsync(contact, input, isNew: true, ct);
        var number = ContactRules.Text(input.Number, Contact.NumberLength, nameof(ContactInput.Number));
        if (number is not null && await NumberTakenAsync(number, ct))
        {
            throw NumberTaken();
        }

        var warnings = await WarningsAsync(contact, ct);
        await using (var tx = await _db.Database.BeginTransactionAsync(ct))
        {
            contact.Number = number ?? await _numbers.NextAsync(_db, ContactsModule.NumberRange, await _clock.TodayAsync(ct), ct);
            _db.Contact.Add(contact);
            _db.Publish(ContactsModule.CreatedEvent, 1, Event(contact));
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (number is not null)
            {
                // the same number was taken at the same moment
                throw NumberTaken();
            }

            await tx.CommitAsync(ct);
        }

        return await ToDtoAsync(contact, warnings, NoMains, ct);
    }

    /// <summary>Changes a contact (its number stays) and publishes <see cref="ContactsModule.UpdatedEvent"/>.</summary>
    /// <param name="appId">The contact.</param>
    /// <param name="input">What to save.</param>
    /// <param name="revision">The revision the caller saw; another one stored now is a <see cref="BizConflictException"/>. Null checks nothing.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">As <see cref="CreateAsync"/>, and <c>not_found</c>, <c>locked</c>, <c>conflict</c>, <c>kind_linked</c>.</exception>
    public async Task<ContactDto> UpdateAsync(Guid appId, ContactInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(ContactsModule.Write);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var contact = await FindAsync(appId, ct);
        _db.ExpectRevision(contact, revision);
        if (contact.Status == ContactStatus.Locked)
        {
            throw new BizException("locked", "contacts.Error.Locked");
        }

        // the persons of a company and its subsidiaries need it to stay one
        if (input.Kind != contact.Kind
            && (await _db.ContactLink.AnyAsync(l => l.PersonId == contact.Id || l.OrganizationId == contact.Id, ct) || await _db.Contact.AnyAsync(c => c.ParentId == contact.Id, ct)))
        {
            throw new BizException("kind_linked", "contacts.Error.KindLinked") { Field = nameof(ContactInput.Kind) };
        }

        var before = (contact.Name, contact.LastName);
        await ApplyAsync(contact, input, isNew: false, ct);
        if (before != (contact.Name, contact.LastName))
        {
            // its name stands with the contacts it is linked to, and orders them
            var links = await _db.ContactLink.Include(l => l.Person).Include(l => l.Organization).Where(l => l.PersonId == contact.Id || l.OrganizationId == contact.Id).ToListAsync(ct);
            links.ForEach(l => _db.ShowAnew(l.PersonId == contact.Id ? l.Organization : l.Person));
        }

        var warnings = await WarningsAsync(contact, ct);
        _db.Publish(ContactsModule.UpdatedEvent, 1, Event(contact));
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ToDtoAsync(contact, warnings, await MainContactsAsync([contact.Id], ct), ct);
    }

    /// <summary>
    /// Deletes a contact softly, with its addresses, links and history, and publishes <see cref="ContactsModule.DeletedEvent"/>; companies that
    /// had it as their parent lose the parent. When a document within its retention period names the contact (<see cref="IContactUsage"/>,
    /// <see cref="RetentionYears"/> years after the end of the document's year), it is locked instead and
    /// <see cref="ContactsModule.UpdatedEvent"/> is published.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c> (without <see cref="ContactsModule.Delete"/>), <c>not_found</c>, <c>no_company</c>, <c>conflict</c>.</exception>
    public async Task<ContactRemoval> DeleteAsync(Guid appId, long? revision = null, CancellationToken ct = default)
    {
        _host.Actor.Demand(ContactsModule.Delete);
        var contact = await FindAsync(appId, ct);
        _db.ExpectRevision(contact, revision);
        if (await RetainedAsync(appId, ct))
        {
            if (contact.Status != ContactStatus.Locked)
            {
                contact.Status = ContactStatus.Locked;
                _db.Publish(ContactsModule.UpdatedEvent, 1, Event(contact));
                await _db.SaveChangesAsync(ct);
            }

            return ContactRemoval.Locked;
        }

        var addresses = await _db.ContactAddress.Where(a => a.ContactId == contact.Id).ToListAsync(ct);
        var notes = await _db.ContactNote.Where(n => n.ContactId == contact.Id).ToListAsync(ct);
        var links = await _db.ContactLink.Include(l => l.Organization).Include(l => l.Person).Where(l => l.PersonId == contact.Id || l.OrganizationId == contact.Id).ToListAsync(ct);
        var children = await _db.Contact.Where(c => c.ParentId == contact.Id).ToListAsync(ct);
        _db.ContactAddress.RemoveRange(addresses);
        _db.ContactNote.RemoveRange(notes);
        _db.ContactLink.RemoveRange(links);
        links.ForEach(l => _db.ShowAnew(l.PersonId == contact.Id ? l.Organization : l.Person));
        children.ForEach(c => c.ParentId = null);
        _db.Contact.Remove(contact);
        _db.Publish(ContactsModule.DeletedEvent, 1, Event(contact));
        await _db.SaveChangesAsync(ct);
        return ContactRemoval.Deleted;
    }

    // ------------------------------------------------------------------------------------------------------------- inside the module

    /// <summary>The contact of the company with <paramref name="appId"/>, tracked.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>.</exception>
    internal async Task<Contact> FindAsync(Guid appId, CancellationToken ct)
    {
        RequireCompany();
        return await _db.Contact.FirstOrDefaultAsync(c => c.AppId == appId, ct) ?? throw NotFound();
    }

    internal static BizException NotFound() => new("not_found", "contacts.Error.NotFound");

    internal static ContactEvent Event(Contact c) => new(c.AppId, c.Number, c.Kind, c.Name, c.IsCustomer, c.IsSupplier, c.Status);

    /// <summary>The row of the list, made in the database.</summary>
    internal static readonly Expression<Func<Contact, ContactListItem>> ListItem = c =>
        new ContactListItem(c.AppId, c.Number, c.Kind, c.Status, c.IsCustomer, c.IsSupplier, c.Name, c.City, c.Country, c.Email, c.Phone, c.Group, c.Revision) { Updated = c.UpdateDate };

    /// <summary>The search of the list, the picker and the record source: name, number, e-mail, city, VAT id.</summary>
    internal static IQueryable<Contact> Search(IQueryable<Contact> contacts, string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return contacts;
        }

        var like = SqlLike.Contains(trimmed);
        var vatId = VatId.Normalize(trimmed);
        return contacts.Where(c => EF.Functions.ILike(c.Name, like, SqlLike.Escape)
            || EF.Functions.ILike(c.Number, like, SqlLike.Escape)
            || (c.Email != null && EF.Functions.ILike(c.Email, like, SqlLike.Escape))
            || (c.City != null && EF.Functions.ILike(c.City, like, SqlLike.Escape))
            || (vatId.Length > 0 && c.VatId != null && c.VatId.Contains(vatId)));
    }

    // ------------------------------------------------------------------------------------------------------------- rules

    private async Task ApplyAsync(Contact contact, ContactInput input, bool isNew, CancellationToken ct)
    {
        if (input.Status == ContactStatus.Locked)
        {
            throw new BizException(ContactRules.Invalid, "contacts.Error.StatusLocked") { Field = nameof(ContactInput.Status) };
        }

        var title = ContactRules.Text(input.Title, Contact.ShortLength, nameof(ContactInput.Title));
        var first = ContactRules.Text(input.FirstName, 100, nameof(ContactInput.FirstName));
        var last = ContactRules.Text(input.LastName, 100, nameof(ContactInput.LastName));
        string name;
        if (input.Kind == ContactKind.Person)
        {
            if (last is null)
            {
                throw new BizException(ContactRules.Required, "contacts.Error.LastNameRequired") { Field = nameof(ContactInput.LastName) };
            }

            name = string.Join(' ', new[] { title, first, last }.OfType<string>());
        }
        else
        {
            name = ContactRules.Text(input.Name) ?? throw new BizException(ContactRules.Required, "contacts.Error.NameRequired") { Field = nameof(ContactInput.Name) };
        }

        if (name.Length > Contact.NameLength)
        {
            throw new BizException(ContactRules.TooLong, "contacts.Error.TooLong", Contact.NameLength) { Field = nameof(ContactInput.Name) };
        }

        var email = ContactRules.Email(input.Email, nameof(ContactInput.Email));
        if (email is null && RequiresEmail)
        {
            throw new BizException(ContactRules.Required, "contacts.Error.EmailRequired") { Field = nameof(ContactInput.Email) };
        }

        var invoiceEmail = ContactRules.Email(input.InvoiceEmail, nameof(ContactInput.InvoiceEmail));
        var website = ContactRules.Website(input.Website, nameof(ContactInput.Website));
        var country = ContactRules.Country(input.Country, isNew ? await DefaultCountryAsync(ct) : null, nameof(ContactInput.Country));
        var language = ContactRules.Language(input.Language, nameof(ContactInput.Language));

        var vatId = VatId.Normalize(input.VatId);
        if (vatId.Length > 0 && !VatId.IsPlausible(vatId))
        {
            throw new BizException(ContactRules.Invalid, "contacts.Error.VatId") { Field = nameof(ContactInput.VatId) };
        }

        var iban = Iban.Normalize(input.Iban);
        if (iban.Length > 0 && !Iban.IsValid(iban))
        {
            throw new BizException(ContactRules.Invalid, "contacts.Error.Iban") { Field = nameof(ContactInput.Iban) };
        }

        var bic = Bic.Normalize(input.Bic);
        if (bic.Length > 0 && !Bic.IsValid(bic))
        {
            throw new BizException(ContactRules.Invalid, "contacts.Error.Bic") { Field = nameof(ContactInput.Bic) };
        }

        if (input.PaymentTermDays is < 0 or > 365)
        {
            throw new BizException(ContactRules.Invalid, "contacts.Error.PaymentTermDays", 0, 365) { Field = nameof(ContactInput.PaymentTermDays) };
        }

        // a case the country does not know is refused when it is chosen, never when it was stored before (a company that changed its country)
        var taxCase = ContactRules.Text(input.TaxCase);
        if (taxCase is not null && taxCase != contact.TaxCase && (await _taxes.ForCompanyAsync(ct)).Case(taxCase) is null)
        {
            throw new BizException(ContactRules.Invalid, "contacts.Error.TaxCase") { Field = nameof(ContactInput.TaxCase) };
        }

        var salutation = await InListAsync(ContactsModule.SalutationList, input.Salutation, nameof(ContactInput.Salutation), ct);
        var industry = await InListAsync(ContactsModule.IndustryList, input.Industry, nameof(ContactInput.Industry), ct);
        var group = await InListAsync(ContactsModule.GroupList, input.Group, nameof(ContactInput.Group), ct);
        var source = await InListAsync(ContactsModule.SourceList, input.Source, nameof(ContactInput.Source), ct);

        // a key of the same list as the group: the prices of an item name it (items, IItemReader)
        var priceGroup = await InListAsync(ContactsModule.GroupList, input.PriceGroup, nameof(ContactInput.PriceGroup), ct);
        var parent = await ParentAsync(isNew ? null : contact.Id, input.ParentId, ct);

        var custom = await _fields.ValidateAsync(ContactsModule.ContactType, input.CustomPost ?? CustomFieldJson.Read(input.CustomFields), contact.CustomValues, ct);
        if (custom.Errors.FirstOrDefault() is { Key: { } key, Value: { } error })
        {
            throw new BizException(ContactRules.Invalid, error.TextKey, [.. error.Args]) { Field = CustomFieldPrefix + key };
        }

        contact.Kind = input.Kind;
        contact.Status = input.Status;
        contact.IsCustomer = input.IsCustomer;
        contact.IsSupplier = input.IsSupplier;
        contact.Name = name;
        contact.Addition = ContactRules.Text(input.Addition, Contact.TextLength, nameof(ContactInput.Addition));
        contact.Salutation = salutation;
        contact.Title = title;
        contact.FirstName = first;
        contact.LastName = last;
        contact.Email = email;
        contact.Phone = ContactRules.Text(input.Phone, Contact.ShortLength, nameof(ContactInput.Phone));
        contact.Mobile = ContactRules.Text(input.Mobile, Contact.ShortLength, nameof(ContactInput.Mobile));
        contact.Website = website;
        contact.Street = ContactRules.Text(input.Street, Contact.TextLength, nameof(ContactInput.Street));
        contact.PostalCode = ContactRules.Text(input.PostalCode, 20, nameof(ContactInput.PostalCode));
        contact.City = ContactRules.Text(input.City, 100, nameof(ContactInput.City));
        contact.Country = country;
        contact.Language = language;
        contact.IsBusiness = input.IsBusiness ?? input.Kind == ContactKind.Company;
        contact.VatId = vatId.Length == 0 ? null : vatId;
        contact.TaxNumber = ContactRules.Text(input.TaxNumber, 30, nameof(ContactInput.TaxNumber));
        contact.BuyerReference = ContactRules.Text(input.BuyerReference, Contact.ShortLength, nameof(ContactInput.BuyerReference));
        contact.InvoiceEmail = invoiceEmail;
        contact.Iban = iban.Length == 0 ? null : iban;
        contact.Bic = bic.Length == 0 ? null : bic;
        contact.PaymentTermDays = input.PaymentTermDays;
        contact.TaxCase = taxCase;
        contact.PriceGroup = priceGroup;
        contact.Industry = industry;
        contact.Group = group;
        contact.Source = source;
        contact.ParentId = parent;
        contact.Tags = [.. (input.Tags ?? []).Select(t => t?.Trim() ?? string.Empty).Where(t => t.Length is > 0 and <= 40).Distinct(StringComparer.OrdinalIgnoreCase).Take(20)];
        contact.Remarks = ContactRules.Text(input.Remarks, Contact.RemarksLength, nameof(ContactInput.Remarks));
        contact.CustomValues = custom.Json;
    }

    /// <summary>The name of a custom field in a form and in an error (<c>cf.&lt;key&gt;</c>).</summary>
    internal const string CustomFieldPrefix = "cf.";

    /// <summary>A key of the value list <paramref name="list"/>; null for none.</summary>
    /// <exception cref="BizException"><c>not_in_list</c>.</exception>
    private async Task<string?> InListAsync(string list, string? value, string field, CancellationToken ct)
    {
        var key = ContactRules.Text(value);
        if (key is null)
        {
            return null;
        }

        return (await _lookups.ValuesAsync(list, includeInactive: true, ct)).Any(v => v.Key == key)
            ? key
            : throw new BizException(ContactRules.NotInList, "contacts.Error.NotInList") { Field = field };
    }

    /// <summary>
    /// The inner id of the parent company: never the contact itself, never one of its descendants (walking up from the parent must not meet the
    /// contact), always a company of the company. A contact that exists needs a transaction: two moves at once could put two companies below each
    /// other, so one waits for the other.
    /// </summary>
    /// <exception cref="BizException"><c>parent_self</c>, <c>parent_descendant</c>, <c>parent_unknown</c> at the field <c>ParentId</c>.</exception>
    private async Task<long?> ParentAsync(long? id, Guid? parentAppId, CancellationToken ct)
    {
        if (parentAppId is not { } wanted || wanted == Guid.Empty)
        {
            return null;
        }

        if (id is not null)
        {
            await _db.LockAllAsync<Contact>(ct);
        }

        var parent = await _db.Contact.AsNoTracking().Where(c => c.AppId == wanted).Select(c => new { c.Id, c.Kind }).FirstOrDefaultAsync(ct)
            ?? throw new BizException("parent_unknown", "contacts.Error.ParentUnknown") { Field = nameof(ContactInput.ParentId) };
        if (parent.Id == id)
        {
            throw new BizException("parent_self", "contacts.Error.ParentSelf") { Field = nameof(ContactInput.ParentId) };
        }

        if (parent.Kind != ContactKind.Company)
        {
            throw new BizException("parent_unknown", "contacts.Error.ParentUnknown") { Field = nameof(ContactInput.ParentId) };
        }

        var seen = new HashSet<long>();
        long? current = parent.Id;
        while (id is not null && current is { } c && seen.Add(c))
        {
            if (c == id)
            {
                throw new BizException("parent_descendant", "contacts.Error.ParentDescendant") { Field = nameof(ContactInput.ParentId) };
            }

            current = await _db.Contact.AsNoTracking().Where(x => x.Id == c).Select(x => x.ParentId).FirstOrDefaultAsync(ct);
        }

        return parent.Id;
    }

    /// <summary>Whether a contact (deleted ones too: their numbers stand on old documents) carries <paramref name="number"/>.</summary>
    private Task<bool> NumberTakenAsync(string number, CancellationToken ct) =>
        _db.Contact.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(c => c.Number == number, ct);

    private static BizException NumberTaken() => new("number_taken", "contacts.Error.NumberTaken") { Field = nameof(ContactInput.Number) };

    /// <summary>A second contact with the same VAT id, or the same name and postal code: a warning, no refusal.</summary>
    private async Task<IReadOnlyList<string>> WarningsAsync(Contact contact, CancellationToken ct)
    {
        var self = contact.AppId;
        var name = contact.Name.ToLower(System.Globalization.CultureInfo.InvariantCulture);
        var others = _db.Contact.AsNoTracking().Where(c => c.AppId != self);
        var duplicate = (contact.VatId is { } vatId && await others.AnyAsync(c => c.VatId == vatId, ct))
            || (contact.PostalCode is { } postalCode && await others.AnyAsync(c => c.PostalCode == postalCode && c.Name.ToLower() == name, ct));
        return duplicate ? [DuplicateSuspected] : [];
    }

    /// <summary>Whether a document within its retention period names the contact: the module <c>tax</c> says until when (S-03), without it the rule of this module.</summary>
    private async Task<bool> RetainedAsync(Guid appId, CancellationToken ct)
    {
        if (await _retention().RetainedUntilAsync(new RecordRef(ContactsModule.ContactType, appId), ct) is { } until)
        {
            return await _clock.TodayAsync(ct) <= until;
        }

        DateOnly? last = null;
        foreach (var usage in _usages)
        {
            if (await usage.LastUsedAsync(appId, ct) is { } used && (last is null || used > last))
            {
                last = used;
            }
        }

        // kept until the end of the year RetentionYears after the document's year
        return last is { } date && await _clock.TodayAsync(ct) <= new DateOnly(date.Year + RetentionYears, 12, 31);
    }

    private void RequireCompany()
    {
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }
    }

    /// <summary>
    /// By the inner id of a contact the other side of its first link, in the order of <see cref="ContactLinkService"/>: of a company its main contact person,
    /// of a person the company it mainly works for. One question for all of <paramref name="ids"/>.
    /// </summary>
    private async Task<IReadOnlyDictionary<long, (Guid Id, string Name)>> MainContactsAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        var persons = await _db.ContactLink.AsNoTracking().Where(l => ids.Contains(l.OrganizationId))
            .OrderByDescending(l => l.IsPrimary).ThenBy(l => l.Person.LastName).ThenBy(l => l.Person.Name)
            .Select(l => new { Of = l.OrganizationId, l.Person.AppId, l.Person.Name }).ToListAsync(ct);
        var companies = await _db.ContactLink.AsNoTracking().Where(l => ids.Contains(l.PersonId))
            .OrderByDescending(l => l.IsPrimary).ThenBy(l => l.Organization.Name)
            .Select(l => new { Of = l.PersonId, l.Organization.AppId, l.Organization.Name }).ToListAsync(ct);
        var mains = new Dictionary<long, (Guid Id, string Name)>();
        foreach (var other in persons.Concat(companies))
        {
            mains.TryAdd(other.Of, (other.AppId, other.Name));
        }

        return mains;
    }

    private static readonly Dictionary<long, (Guid Id, string Name)> NoMains = [];

    /// <summary>The DTO of a contact, with the id of its parent and its main contact.</summary>
    private async Task<ContactDto> ToDtoAsync(Contact c, IReadOnlyList<string> warnings, IReadOnlyDictionary<long, (Guid Id, string Name)> mains, CancellationToken ct)
    {
        (Guid Id, string Name)? main = mains.TryGetValue(c.Id, out var other) ? other : null;
        Guid? parent = c.ParentId is { } parentId
            ? await _db.Contact.AsNoTracking().Where(p => p.Id == parentId).Select(p => (Guid?)p.AppId).FirstOrDefaultAsync(ct)
            : null;
        return new ContactDto
        {
            Id = c.AppId,
            Number = c.Number,
            Kind = c.Kind,
            Status = c.Status,
            IsCustomer = c.IsCustomer,
            IsSupplier = c.IsSupplier,
            Name = c.Name,
            Addition = c.Addition,
            Salutation = c.Salutation,
            Title = c.Title,
            FirstName = c.FirstName,
            LastName = c.LastName,
            Email = c.Email,
            Phone = c.Phone,
            Mobile = c.Mobile,
            Website = c.Website,
            Street = c.Street,
            PostalCode = c.PostalCode,
            City = c.City,
            Country = c.Country,
            Language = c.Language,
            IsBusiness = c.IsBusiness,
            VatId = c.VatId,
            TaxNumber = c.TaxNumber,
            BuyerReference = c.BuyerReference,
            InvoiceEmail = c.InvoiceEmail,
            Iban = c.Iban,
            Bic = c.Bic,
            PaymentTermDays = c.PaymentTermDays,
            TaxCase = c.TaxCase,
            PriceGroup = c.PriceGroup,
            Industry = c.Industry,
            Group = c.Group,
            Source = c.Source,
            ParentId = parent,
            MainContactId = main?.Id,
            MainContactName = main?.Name,
            Tags = c.Tags,
            Remarks = c.Remarks,
            CustomFields = CustomFieldJson.Element(c.CustomValues),
            Revision = c.Revision,
            Created = c.CreateDate,
            Updated = c.UpdateDate,
            Warnings = warnings,
        };
    }

    /// <summary>The list (K-12) with the groups of the company and its custom fields as filters.</summary>
    private async Task<ListSpec<Contact>> SpecAsync(CancellationToken ct)
    {
        IReadOnlyList<FilterOptionDto> groups = _host.Actor.CompanyId is null
            ? []
            : [.. (await _lookups.ValuesAsync(ContactsModule.GroupList, includeInactive: false, ct)).Select(v => new FilterOptionDto(v.Key, v.Label))];
        var customFilters = _host.Actor.CompanyId is null ? [] : await _fields.FiltersAsync(ContactsModule.ContactType, ct);
        var spec = BaseList with
        {
            Filters =
            [
                .. BaseList.Filters,
                new FilterSpec<Contact>("group", "contacts.List.Filter.Group", groups, (q, v) => q.Where(c => c.Group == v)) { Literal = true },
            ],
        };
        return spec.WithCustomFields(ContactsModule.ContactType, c => c.CustomValues, customFilters);
    }

    private static readonly ListSpec<Contact> BaseList = new()
    {
        Id = ListId,
        Title = "contacts.List.Title",
        Search = Search,
        Filters =
        [
            new FilterSpec<Contact>(
                "role",
                "contacts.List.Filter.Role",
                [
                    new FilterOptionDto(ContactQuery.Customer, "contacts.Role.Customer"),
                    new FilterOptionDto(ContactQuery.Supplier, "contacts.Role.Supplier"),
                    new FilterOptionDto(ContactQuery.Lead, "contacts.Role.Lead"),
                ],
                (q, v) => v switch
                {
                    ContactQuery.Customer => q.Where(c => c.IsCustomer),
                    ContactQuery.Supplier => q.Where(c => c.IsSupplier),
                    _ => q.Where(c => !c.IsCustomer && !c.IsSupplier),
                }),
            new FilterSpec<Contact>(
                "kind",
                "contacts.List.Filter.Kind",
                [new FilterOptionDto("company", "contacts.Kind.Company"), new FilterOptionDto("person", "contacts.Kind.Person")],
                (q, v) => v == "person" ? q.Where(c => c.Kind == ContactKind.Person) : q.Where(c => c.Kind == ContactKind.Company)),
            new FilterSpec<Contact>(
                "status",
                "contacts.List.Filter.Status",
                [
                    new FilterOptionDto("lead", "contacts.Status.Lead"),
                    new FilterOptionDto("active", "contacts.Status.Active"),
                    new FilterOptionDto("inactive", "contacts.Status.Inactive"),
                    new FilterOptionDto("locked", "contacts.Status.Locked"),
                ],
                (q, v) => v switch
                {
                    "lead" => q.Where(c => c.Status == ContactStatus.Lead),
                    "inactive" => q.Where(c => c.Status == ContactStatus.Inactive),
                    "locked" => q.Where(c => c.Status == ContactStatus.Locked),
                    _ => q.Where(c => c.Status == ContactStatus.Active),
                }),
        ],
        Sorts =
        [
            SortSpec<Contact>.By("name", "contacts.List.Sort.Name", c => c.Name),
            SortSpec<Contact>.By("number", "contacts.List.Sort.Number", c => c.Number),
            SortSpec<Contact>.By("city", "contacts.List.Sort.City", c => c.City),
            SortSpec<Contact>.By("updated", "contacts.List.Sort.Updated", c => c.UpdateDate),
        ],
        DefaultSort = "name",
        Columns =
        [
            new ColumnSpec("number", "contacts.Column.Number"),
            new ColumnSpec("name", "contacts.Column.Name", Fixed: true),
            new ColumnSpec("role", "contacts.Column.Role"),
            new ColumnSpec("city", "contacts.Column.City"),
            new ColumnSpec("email", "contacts.Column.Email"),
            new ColumnSpec("phone", "contacts.Column.Phone", Visible: false),
            new ColumnSpec("status", "contacts.Column.Status"),
            new ColumnSpec("updated", "contacts.Column.Updated", Visible: false),
        ],
    };
}
