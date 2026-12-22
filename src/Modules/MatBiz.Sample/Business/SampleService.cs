using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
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

    /// <summary>The id of the list of notes (saved views are kept under it).</summary>
    public const string ListId = "sample.notes";

    /// <summary>The list of notes (K-12): search in title and text, a filter "with text / without text", three sorts, three columns.</summary>
    private static readonly ListSpec<Note> NoteList = new()
    {
        Id = ListId,
        Title = "sample.List.Title",
        Search = (notes, text) => notes.Where(n => EF.Functions.ILike(n.Title, SqlLike.Contains(text), SqlLike.Escape) || EF.Functions.ILike(n.Body, SqlLike.Contains(text), SqlLike.Escape)),
        Filters =
        [
            new FilterSpec<Note>(
                "text",
                "sample.List.Filter.Text",
                [new FilterOptionDto("with", "sample.List.Filter.Text.With"), new FilterOptionDto("without", "sample.List.Filter.Text.Without")],
                (notes, value) => value == "with" ? notes.Where(n => n.Body != string.Empty) : notes.Where(n => n.Body == string.Empty)),
        ],
        Sorts =
        [
            SortSpec<Note>.By("title", "sample.List.Sort.Title", n => n.Title),
            SortSpec<Note>.By("updated", "sample.List.Sort.Updated", n => n.UpdateDate),
            SortSpec<Note>.By("created", "sample.List.Sort.Created", n => n.CreateDate),
        ],
        DefaultSort = "title",
        Columns =
        [
            new ColumnSpec("title", "sample.Column.Title", Fixed: true),
            new ColumnSpec("body", "sample.Column.Body"),
            new ColumnSpec("updated", "sample.Column.Updated"),
            new ColumnSpec("created", "sample.Column.Created", Visible: false),
        ],
    };

    /// <summary>What the list of notes offers, in the language of the one who acts.</summary>
    public Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) => Task.FromResult(NoteList.Describe(_host.Actor.Language));

    /// <summary>One page of the notes of the company (search, filter, sort, page of <paramref name="request"/>); an empty page without a company.</summary>
    public async Task<PageResult<SampleNoteDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_host.Actor.CompanyId is null)
        {
            return new PageResult<SampleNoteDto>([], 0, 0, 1, NoteList.PageSize);
        }

        return await ListRunner.RunAsync(
            _db.Note.AsNoTracking(),
            request,
            NoteList,
            n => new SampleNoteDto(n.AppId, n.Title, n.Body, n.Revision) { Created = n.CreateDate, Updated = n.UpdateDate },
            ct);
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
        var title = Check(input);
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

    /// <summary>
    /// The rules of <see cref="SaveAsync"/> without saving (the test run of an import, K-21): the right to write and the title.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>required</c>, <c>too_long</c>.</exception>
    public Task ValidateAsync(SampleNoteInput input, CancellationToken ct = default)
    {
        Check(input);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Every note of the list (K-12) for <paramref name="request"/> without pages (an export, K-21): its search, filter and sort; none without a company.
    /// </summary>
    public async IAsyncEnumerable<SampleNoteDto> ExportAsync(ListRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_host.Actor.CompanyId is null)
        {
            yield break;
        }

        await foreach (var note in ListRunner.AllAsync(
            _db.Note.AsNoTracking(),
            request,
            NoteList,
            n => new SampleNoteDto(n.AppId, n.Title, n.Body, n.Revision) { Created = n.CreateDate, Updated = n.UpdateDate }).WithCancellation(ct))
        {
            yield return note;
        }
    }

    /// <summary>The rules of a note: the right to write, a title of at most <see cref="Note.TitleLength"/> characters; the trimmed title.</summary>
    private string Check(SampleNoteInput input)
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

        return title;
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

    private static SampleNoteDto ToDto(Note note) => new(note.AppId, note.Title, note.Body, note.Revision) { Created = note.CreateDate, Updated = note.UpdateDate };

    /// <summary>The payload of the events of a note.</summary>
    /// <param name="Id">The note.</param>
    /// <param name="Title">Its title.</param>
    internal sealed record NoteEvent(Guid Id, string Title);
}
