using MatBiz.Contracts;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Hosting;
using MatBiz.Sample.Data;
using MatBiz.Sample.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Sample.Business;

/// <summary>
/// The business layer of the sample module: what pages and the API call. It speaks DTOs only and asks <see cref="IBizHost"/> who acts; the
/// notes are those of the actor's company (the context filters and guards it).
/// </summary>
public sealed class SampleService
{
    /// <summary>The type of the event of a saved note.</summary>
    public const string SavedEvent = "sample.note.saved";

    /// <summary>The type of the event of a deleted note.</summary>
    public const string DeletedEvent = "sample.note.deleted";

    /// <summary>The kind of record of a note (change log, audit log, history).</summary>
    public const string RecordType = "sample.note";

    private readonly IBizHost _host;
    private readonly SampleDbContext _db;

    // The context is internal, so the constructor is too: the container cannot call an internal constructor by itself, the module registers
    // a factory (SampleModule.ConfigureServices). Nobody outside the module builds the service.
    internal SampleService(IBizHost host, SampleDbContext db)
    {
        _host = host;
        _db = db;
    }

    /// <summary>The notes of the company, by title; none without a company.</summary>
    public async Task<IReadOnlyList<SampleNoteDto>> ListAsync(CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null)
        {
            return [];
        }

        var notes = await _db.Note.AsNoTracking().OrderBy(n => n.Title).ThenBy(n => n.Id).ToListAsync(ct);
        return [.. notes.Select(ToDto)];
    }

    /// <summary>One note of the company; null when there is none with this id (or it is deleted, or of another company).</summary>
    public async Task<SampleNoteDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null)
        {
            return null;
        }

        var note = await _db.Note.AsNoTracking().FirstOrDefaultAsync(n => n.AppId == id, ct);
        return note is null ? null : ToDto(note);
    }

    /// <summary>Creates a note (<see cref="SampleNoteInput.Id"/> null) or changes one, and publishes <see cref="SavedEvent"/>.</summary>
    /// <param name="input">What to save.</param>
    /// <param name="revision">The revision the caller saw; another one stored now is a <see cref="BizConflictException"/>. Null checks nothing.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c> (without <see cref="SampleModule.NotesWrite"/>), <c>required</c>, <c>too_long</c>, <c>not_found</c>, <c>no_company</c>, <c>conflict</c>.</exception>
    public async Task<SampleNoteDto> SaveAsync(SampleNoteInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(SampleModule.NotesWrite);
        var title = input.Title?.Trim() ?? string.Empty;
        if (title.Length == 0)
        {
            throw new BizException("required", "sample.Error.TitleRequired") { Field = nameof(SampleNoteInput.Title) };
        }

        if (title.Length > Note.TitleLength)
        {
            throw new BizException("too_long", "sample.Error.TitleTooLong", Note.TitleLength) { Field = nameof(SampleNoteInput.Title) };
        }

        Note note;
        if (input.Id is { } id)
        {
            note = await FindAsync(id, ct);
            _db.ExpectRevision(note, revision);
        }
        else
        {
            // the id is made here, so the event can name the new note
            note = new Note { AppId = Guid.CreateVersion7() };
            _db.Note.Add(note);
        }

        note.Title = title;
        note.Body = input.Body?.Trim() ?? string.Empty;
        _db.Publish(SavedEvent, 1, new NoteEvent(note.AppId, note.Title));
        await _db.SaveChangesAsync(ct);
        return ToDto(note);
    }

    /// <summary>Deletes a note (softly: the row stays, the list no longer shows it) and publishes <see cref="DeletedEvent"/>.</summary>
    /// <param name="id">The note.</param>
    /// <param name="revision">The revision the caller saw; null checks nothing.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>no_company</c>, <c>conflict</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _host.Actor.Demand(SampleModule.NotesWrite);
        var note = await FindAsync(id, ct);
        _db.ExpectRevision(note, revision);
        _db.Note.Remove(note);
        _db.Publish(DeletedEvent, 1, new NoteEvent(note.AppId, note.Title));
        await _db.SaveChangesAsync(ct);
    }

    private async Task<Note> FindAsync(Guid id, CancellationToken ct)
    {
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        return await _db.Note.FirstOrDefaultAsync(n => n.AppId == id, ct)
               ?? throw new BizException("not_found", "sample.Error.NotFound");
    }

    private static SampleNoteDto ToDto(Note note) => new(note.AppId, note.Title, note.Body, note.Revision);

    /// <summary>The payload of the events of a note.</summary>
    /// <param name="Id">The note.</param>
    /// <param name="Title">Its title.</param>
    private sealed record NoteEvent(Guid Id, string Title);
}
