using MatBiz.Contacts.Data;
using MatBiz.Contacts.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Contacts.Business;

/// <summary>
/// The history of a contact (port of generation 2's <c>CustomerService.AddNoteAsync</c>): notes, calls, meetings and e-mails with a time and
/// a text of at most <see cref="ContactNote.TextLength"/> characters. An entry is never changed, only deleted (softly). Adding publishes
/// <see cref="ContactsModule.NoteAddedEvent"/>.
/// </summary>
public sealed class ContactNoteService
{
    private readonly IBizHost _host;
    private readonly ContactsDbContext _db;
    private readonly IAccounts _accounts;

    internal ContactNoteService(IBizHost host, ContactsDbContext db, IAccounts accounts)
    {
        _host = host;
        _db = db;
        _accounts = accounts;
    }

    /// <summary>The entries of a contact with who wrote them, newest first.</summary>
    public async Task<IReadOnlyList<NoteDto>> ListAsync(Guid contactAppId, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null || !_host.Actor.Has(ContactsModule.Read))
        {
            return [];
        }

        var notes = await _db.ContactNote.AsNoTracking()
            .Where(n => n.Contact.AppId == contactAppId)
            .OrderByDescending(n => n.OccurredAt).ThenByDescending(n => n.Id)
            .Select(n => new { n.AppId, n.Kind, n.OccurredAt, n.Text, Writer = n.CreateUserId })
            .ToListAsync(ct);
        long[] writers = [.. notes.Select(n => n.Writer).OfType<long>().Distinct()];
        var names = writers.Length == 0 ? [] : (await _accounts.FindAsync(writers, ct)).ToDictionary(p => p.Id, p => p.Name);
        return [.. notes.Select(n => new NoteDto(n.AppId, contactAppId, n.Kind, n.OccurredAt, n.Text, n.Writer is { } writer ? names.GetValueOrDefault(writer) : null))];
    }

    /// <summary>Writes an entry to the history of a contact (a locked one too: the history goes on).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>required</c> (Text), <c>too_long</c> (Text), <c>invalid</c> (Kind), <c>id_taken</c>.</exception>
    public async Task<NoteDto> AddAsync(Guid contactAppId, NoteInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(ContactsModule.Write);
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        var text = ContactRules.Text(input.Text) ?? throw new BizException(ContactRules.Required, "contacts.Error.NoteRequired") { Field = nameof(NoteInput.Text) };
        if (text.Length > ContactNote.TextLength)
        {
            throw new BizException(ContactRules.TooLong, "contacts.Error.TooLong", ContactNote.TextLength) { Field = nameof(NoteInput.Text) };
        }

        if (!Enum.IsDefined(input.Kind))
        {
            throw new BizException(ContactRules.Invalid, "contacts.Error.NoteKind") { Field = nameof(NoteInput.Kind) };
        }

        var contact = await _db.Contact.FirstOrDefaultAsync(c => c.AppId == contactAppId, ct) ?? throw ContactService.NotFound();
        var note = new ContactNote
        {
            AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            Contact = contact,
            ContactId = contact.Id,
            Kind = input.Kind,
            Text = text,
            OccurredAt = input.OccurredAt is { } at ? DateTime.SpecifyKind(at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : at, DateTimeKind.Utc) : _host.Clock.GetUtcNow().UtcDateTime,
        };
        _db.ContactNote.Add(note);
        _db.Publish(ContactsModule.NoteAddedEvent, 1, new ContactNoteEvent(note.AppId, contact.AppId, note.Kind, text.Length > 200 ? text[..200] : text));
        await _db.SaveChangesAsync(ct);
        return new NoteDto(note.AppId, contact.AppId, note.Kind, note.OccurredAt, note.Text, _host.Actor.DisplayName);
    }

    /// <summary>Deletes an entry (softly).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task DeleteAsync(Guid noteAppId, CancellationToken ct = default)
    {
        _host.Actor.Demand(ContactsModule.Write);
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        var note = await _db.ContactNote.Include(n => n.Contact).FirstOrDefaultAsync(n => n.AppId == noteAppId, ct)
            ?? throw new BizException("not_found", "contacts.Error.NoteNotFound");
        _db.ContactNote.Remove(note);
        await _db.SaveChangesAsync(ct);
    }
}
