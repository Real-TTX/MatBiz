using MatBiz.Contacts.Data;
using MatBiz.Contacts.Models;
using MatBiz.Contracts.Contacts;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Contacts.Business;

/// <summary>
/// The module's side of <see cref="IContactReader"/> (<c>Provides</c> in the manifest): what other modules read of the contacts of the actor's
/// company. It asks for no right of its own: the calling module has checked its own (a document editor may show the customer of its
/// document to someone who may not open the list of contacts).
/// </summary>
internal sealed class ContactReader(IBizHost host, ContactsDbContext db) : IContactReader
{
    public bool Available => true;

    public async Task<ContactRef?> FindAsync(Guid appId, CancellationToken ct = default) =>
        host.Actor.CompanyId is null ? null : await db.Contact.AsNoTracking().Where(c => c.AppId == appId).Select(Ref).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<ContactRef>> FindManyAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(appIds);
        return host.Actor.CompanyId is null || appIds.Count == 0 ? [] : await db.Contact.AsNoTracking().Where(c => appIds.Contains(c.AppId)).Select(Ref).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ContactRef>> SearchAsync(string? text, ContactRole? role = null, int max = 20, CancellationToken ct = default)
    {
        if (host.Actor.CompanyId is null)
        {
            return [];
        }

        var query = ContactService.Search(db.Contact.AsNoTracking().Where(c => c.Status == ContactStatus.Active), text);
        query = role switch
        {
            ContactRole.Customer => query.Where(c => c.IsCustomer),
            ContactRole.Supplier => query.Where(c => c.IsSupplier),
            _ => query,
        };
        return await query.OrderBy(c => c.Name).ThenBy(c => c.Id).Take(Math.Clamp(max, 1, 200)).Select(Ref).ToListAsync(ct);
    }

    public async Task<ContactSnapshot?> SnapshotAsync(Guid appId, Guid? personAppId = null, CancellationToken ct = default)
    {
        if (host.Actor.CompanyId is null || await db.Contact.AsNoTracking().FirstOrDefaultAsync(c => c.AppId == appId, ct) is not { } contact)
        {
            return null;
        }

        var addresses = await db.ContactAddress.AsNoTracking().Where(a => a.ContactId == contact.Id && a.IsDefault).OrderBy(a => a.Id).ToListAsync(ct);
        var main = Main(contact);
        var billing = addresses.FirstOrDefault(a => a.Kind == AddressKind.Billing) is { } b ? Address(b) : main;
        var shipping = addresses.FirstOrDefault(a => a.Kind == AddressKind.Shipping) is { } s ? Address(s) : main;

        var persons = await PersonsAsync(appId, ct);
        var person = personAppId is { } chosen ? persons.FirstOrDefault(p => p.AppId == chosen) : persons.FirstOrDefault(p => p.IsPrimary);
        return new ContactSnapshot(
            contact.AppId,
            contact.Number,
            contact.Name,
            contact.Addition,
            person,
            personAppId is not null && person?.Email is { } personal ? personal : contact.Email,
            contact.Language,
            contact.IsBusiness,
            contact.VatId,
            contact.TaxNumber,
            contact.BuyerReference,
            contact.InvoiceEmail,
            contact.PaymentTermDays,
            contact.TaxCase,
            contact.PriceGroup,
            billing,
            shipping);
    }

    public async Task<IReadOnlyList<ContactAddressRef>> AddressesAsync(Guid appId, CancellationToken ct = default)
    {
        if (host.Actor.CompanyId is null || await db.Contact.AsNoTracking().FirstOrDefaultAsync(c => c.AppId == appId, ct) is not { } contact)
        {
            return [];
        }

        var further = await db.ContactAddress.AsNoTracking()
            .Where(a => a.ContactId == contact.Id)
            .OrderBy(a => a.Kind).ThenByDescending(a => a.IsDefault).ThenBy(a => a.Id)
            .ToListAsync(ct);
        return [Main(contact), .. further.Select(Address)];
    }

    public async Task<IReadOnlyList<ContactPersonRef>> PersonsAsync(Guid appId, CancellationToken ct = default) =>
        host.Actor.CompanyId is null ? [] : await db.ContactLink.AsNoTracking()
            .Where(l => l.Organization.AppId == appId)
            .OrderByDescending(l => l.IsPrimary).ThenBy(l => l.Person.LastName).ThenBy(l => l.Person.Name).ThenBy(l => l.Id)
            .Select(l => new ContactPersonRef(l.Person.AppId, l.Person.Name, l.Position, l.Department, l.Email ?? l.Person.Email, l.Phone ?? l.Person.Phone, l.IsPrimary))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ContactMatch>> MatchAsync(string? vatId, string? iban, string? name, CancellationToken ct = default)
    {
        const int Max = 10;
        if (host.Actor.CompanyId is null)
        {
            return [];
        }

        var found = new List<ContactMatch>();
        var seen = new HashSet<Guid>();
        var all = db.Contact.AsNoTracking().Where(c => c.Status != ContactStatus.Locked);

        async Task AddAsync(IQueryable<Contact> query, string by)
        {
            if (found.Count >= Max)
            {
                return;
            }

            foreach (var match in await query.OrderBy(c => c.Name).ThenBy(c => c.Id).Take(Max).Select(Ref).ToListAsync(ct))
            {
                if (found.Count < Max && seen.Add(match.AppId))
                {
                    found.Add(new ContactMatch(match, by));
                }
            }
        }

        if (VatId.Spellings(vatId) is { Count: > 0 } vat)
        {
            await AddAsync(all.Where(c => c.VatId != null && vat.Contains(c.VatId)), ContactMatch.ByVatId);
        }

        if (Iban.Normalize(iban) is { Length: > 0 } account)
        {
            await AddAsync(all.Where(c => c.Iban == account), ContactMatch.ByIban);
        }

        if (name?.Trim() is { Length: > 0 } wanted)
        {
            // the same name first, then names that contain it
            var contains = SqlLike.Contains(wanted);
            var same = contains[1..^1];
            await AddAsync(all.Where(c => EF.Functions.ILike(c.Name, same, SqlLike.Escape)), ContactMatch.ByName);
            await AddAsync(all.Where(c => EF.Functions.ILike(c.Name, contains, SqlLike.Escape)), ContactMatch.ByName);
        }

        return found;
    }

    private static readonly System.Linq.Expressions.Expression<Func<Contact, ContactRef>> Ref = c =>
        new ContactRef(c.AppId, c.Number, c.Name, c.Kind, c.IsCustomer, c.IsSupplier, c.Status, c.City, c.Country, c.Group);

    private static ContactAddressRef Main(Contact c) => new(null, null, c.Name, c.Addition, c.Street, c.PostalCode, c.City, c.Country, true);

    private static ContactAddressRef Address(ContactAddress a) => new(a.AppId, a.Kind, a.Name, a.Addition, a.Street, a.PostalCode, a.City, a.Country, a.IsDefault);
}
