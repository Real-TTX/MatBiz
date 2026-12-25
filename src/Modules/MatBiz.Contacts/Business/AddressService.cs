using MatBiz.Contacts.Data;
using MatBiz.Contacts.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Contacts.Business;

/// <summary>
/// The further addresses of a contact (billing, shipping, other; the main address stays on the contact). A city is required; the first
/// address of a kind is its default, a new default takes it from the others, and deleting the default makes the oldest other one of its
/// kind the default. Every change publishes <see cref="ContactsModule.UpdatedEvent"/> of the contact.
/// </summary>
public sealed class AddressService
{
    private readonly IBizHost _host;
    private readonly ContactsDbContext _db;
    private readonly IModuleSettings<ContactsModule> _settings;
    private readonly ICompanyReader _companies;

    internal AddressService(IBizHost host, ContactsDbContext db, IModuleSettings<ContactsModule> settings, ICompanyReader companies)
    {
        _host = host;
        _db = db;
        _settings = settings;
        _companies = companies;
    }

    /// <summary>The further addresses of a contact by kind, the default of a kind first; none for an unknown contact.</summary>
    public async Task<IReadOnlyList<AddressDto>> ListAsync(Guid contactAppId, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null || !_host.Actor.Has(ContactsModule.Read))
        {
            return [];
        }

        return await _db.ContactAddress.AsNoTracking()
            .Where(a => a.Contact.AppId == contactAppId)
            .OrderBy(a => a.Kind).ThenByDescending(a => a.IsDefault).ThenBy(a => a.Id)
            .Select(a => new AddressDto(a.AppId, a.Contact.AppId, a.Kind, a.Name, a.Addition, a.Street, a.PostalCode, a.City, a.Country, a.IsDefault, a.Revision))
            .ToListAsync(ct);
    }

    /// <summary>One address of a contact; null when there is none.</summary>
    public async Task<AddressDto?> GetAsync(Guid contactAppId, Guid addressAppId, CancellationToken ct = default) =>
        (await ListAsync(contactAppId, ct)).FirstOrDefault(a => a.Id == addressAppId);

    /// <summary>Creates (<see cref="AddressInput.Id"/> null, or <paramref name="create"/>) or changes an address of the contact.</summary>
    /// <param name="contactAppId">The contact.</param>
    /// <param name="input">What to save.</param>
    /// <param name="revision">The revision of the address the caller saw; null checks nothing.</param>
    /// <param name="create">Creates one, with <see cref="AddressInput.Id"/> when the caller chose it.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>locked</c>, <c>required</c> (City), <c>too_long</c>, <c>invalid</c> (Country), <c>conflict</c>, <c>id_taken</c>.</exception>
    public async Task<AddressDto> SaveAsync(Guid contactAppId, AddressInput input, long? revision = null, bool create = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(ContactsModule.Write);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var contact = await ContactAsync(contactAppId, ct);
        var city = ContactRules.Text(input.City, 100, nameof(AddressInput.City))
            ?? throw new BizException(ContactRules.Required, "contacts.Error.CityRequired") { Field = nameof(AddressInput.City) };
        var fallback = contact.Country ?? await ContactRules.DefaultCountryAsync(_settings, _companies, ct);
        var countryCode = ContactRules.Country(input.Country, fallback, nameof(AddressInput.Country))!;
        if (!Enum.IsDefined(input.Kind))
        {
            throw new BizException(ContactRules.Invalid, "contacts.Error.AddressKind") { Field = nameof(AddressInput.Kind) };
        }

        ContactAddress address;
        if (!create && input.Id is { } id)
        {
            address = await _db.ContactAddress.FirstOrDefaultAsync(a => a.AppId == id && a.ContactId == contact.Id, ct)
                ?? throw AddressNotFound();
            _db.ExpectRevision(address, revision);
        }
        else
        {
            address = new ContactAddress { AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(), Contact = contact, ContactId = contact.Id };
            _db.ContactAddress.Add(address);
        }

        var (oldKind, wasDefault) = (address.Kind, address.IsDefault);
        address.Kind = input.Kind;
        address.Name = ContactRules.Text(input.Name, Contact.TextLength, nameof(AddressInput.Name));
        address.Addition = ContactRules.Text(input.Addition, Contact.TextLength, nameof(AddressInput.Addition));
        address.Street = ContactRules.Text(input.Street, Contact.TextLength, nameof(AddressInput.Street));
        address.PostalCode = ContactRules.Text(input.PostalCode, 20, nameof(AddressInput.PostalCode));
        address.City = city;
        address.Country = countryCode;

        // one default per kind: the first of a kind is it, a new default takes it from the others
        var others = await _db.ContactAddress.Where(a => a.ContactId == contact.Id && a.Kind == input.Kind && a.AppId != address.AppId).ToListAsync(ct);
        address.IsDefault = input.IsDefault || others.TrueForAll(o => !o.IsDefault);
        if (address.IsDefault)
        {
            others.ForEach(o => o.IsDefault = false);
        }

        // the default that becomes another kind leaves its old one a new default, as deleting it does
        if (wasDefault && oldKind != input.Kind && await OldestAsync(contact.Id, oldKind, address.Id, ct) is { } next)
        {
            next.IsDefault = true;
        }

        _db.Publish(ContactsModule.UpdatedEvent, 1, ContactService.Event(contact));
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new AddressDto(address.AppId, contact.AppId, address.Kind, address.Name, address.Addition, address.Street, address.PostalCode, address.City, address.Country, address.IsDefault, address.Revision);
    }

    /// <summary>Deletes an address (softly); when it was the default, the oldest other address of its kind becomes it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>locked</c>.</exception>
    public async Task DeleteAsync(Guid addressAppId, CancellationToken ct = default)
    {
        _host.Actor.Demand(ContactsModule.Write);
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var owner = await _db.ContactAddress.Where(a => a.AppId == addressAppId).Select(a => (Guid?)a.Contact.AppId).FirstOrDefaultAsync(ct) ?? throw AddressNotFound();
        var contact = await ContactAsync(owner, ct);
        var address = await _db.ContactAddress.FirstOrDefaultAsync(a => a.AppId == addressAppId, ct) ?? throw AddressNotFound();
        _db.ContactAddress.Remove(address);
        if (address.IsDefault && await OldestAsync(contact.Id, address.Kind, address.Id, ct) is { } next)
        {
            next.IsDefault = true;
        }

        _db.Publish(ContactsModule.UpdatedEvent, 1, ContactService.Event(contact));
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>The oldest address of a kind but <paramref name="except"/>: the next default.</summary>
    private Task<ContactAddress?> OldestAsync(long contactId, AddressKind kind, long except, CancellationToken ct) =>
        _db.ContactAddress.Where(a => a.ContactId == contactId && a.Kind == kind && a.Id != except).OrderBy(a => a.Id).FirstOrDefaultAsync(ct);

    private static BizException AddressNotFound() => new("not_found", "contacts.Error.AddressNotFound");

    /// <summary>
    /// The contact, tracked, that may still change, held until the transaction ends: which address is the default is decided by reading the others,
    /// one call at a time.
    /// </summary>
    private async Task<Contact> ContactAsync(Guid appId, CancellationToken ct)
    {
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        var contact = await _db.Contact.FirstOrDefaultAsync(c => c.AppId == appId, ct) ?? throw ContactService.NotFound();
        if (!await _db.LockAsync(contact, ct))
        {
            throw ContactService.NotFound();
        }

        return contact.Status == ContactStatus.Locked ? throw new BizException("locked", "contacts.Error.Locked") : contact;
    }
}
