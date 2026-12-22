using MatBiz.Contacts.Data;
using MatBiz.Contacts.Models;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Contacts.Business;

/// <summary>
/// The source of the kind <c>contacts.contact</c> (K-13): the search over every module, reference fields, <c>/Open/contacts.contact/{id}</c> and
/// <c>IRecordLinks</c>. It finds by name, number, e-mail, city and VAT id, only with <see cref="ContactsModule.Read"/>; the search never offers a
/// locked contact, a link to one still finds it.
/// </summary>
internal sealed class ContactSource(IBizHost host, ContactsDbContext db) : IRecordSource
{
    public string RecordType => ContactsModule.ContactType;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct)
    {
        if (!host.Actor.Has(ContactsModule.Read))
        {
            return null;
        }

        var contact = await db.Contact.AsNoTracking().Where(c => c.AppId == id).Select(c => new { c.AppId, c.Number, c.Name, c.Kind, c.City }).FirstOrDefaultAsync(ct);
        return contact is null ? null : Summary(contact.AppId, contact.Number, contact.Name, contact.Kind, contact.City);
    }

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (!host.Actor.Has(ContactsModule.Read) || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var hits = await ContactService.Search(db.Contact.AsNoTracking().Where(c => c.Status != ContactStatus.Locked), text)
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Take(max)
            .Select(c => new { c.AppId, c.Number, c.Name, c.Kind, c.City })
            .ToListAsync(ct);
        return [.. hits.Select(c => Summary(c.AppId, c.Number, c.Name, c.Kind, c.City))];
    }

    private static RecordSummaryDto Summary(Guid id, string number, string name, ContactKind kind, string? city) =>
        new(new RecordRef(ContactsModule.ContactType, id), name, string.IsNullOrEmpty(city) ? number : number + " \u00b7 " + city, kind == ContactKind.Person ? "user" : "users");
}

/// <summary>The contacts for <c>GET changes</c> (K-16): the same DTO as <c>GET contacts/{appId}</c>, with <see cref="ContactsModule.Read"/>.</summary>
internal sealed class ContactRecords(ContactService contacts) : IChangeRecords
{
    public string RecordType => ContactsModule.ContactType;

    public string? ReadPermission => ContactsModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await contacts.GetManyAsync(ids, ct)).ToDictionary(c => c.Id, c => (object)c);
}

/// <summary>The attachments of a contact (K-15): read with <see cref="ContactsModule.Read"/>, add and remove with <see cref="ContactsModule.Write"/> unless it is locked.</summary>
internal sealed class ContactAttachments(IBizHost host, ContactsDbContext db) : IAttachmentAccess
{
    public string RecordType => ContactsModule.ContactType;

    public async Task<AttachmentRights> ForAsync(Guid recordId, CancellationToken ct = default)
    {
        if (host.Actor.CompanyId is null || !host.Actor.Has(ContactsModule.Read))
        {
            return AttachmentRights.None;
        }

        var status = await db.Contact.AsNoTracking().Where(c => c.AppId == recordId).Select(c => (ContactStatus?)c.Status).FirstOrDefaultAsync(ct);
        return status is null ? AttachmentRights.None : new AttachmentRights(true, status != ContactStatus.Locked && host.Actor.Has(ContactsModule.Write));
    }
}

/// <summary>The numbers of the range <c>contacts.contact</c> that a contact carries (K-08): the range skips them; deleted contacts count.</summary>
internal sealed class ContactNumbers(ContactsDbContext db) : INumberUsage
{
    public string Range => ContactsModule.NumberRange;

    public Task<bool> AnyInUseAsync(IReadOnlyList<string> numbers, CancellationToken ct) =>
        db.Contact.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(c => numbers.Contains(c.Number), ct);
}
