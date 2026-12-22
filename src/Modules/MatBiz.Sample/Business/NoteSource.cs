using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Sample.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Sample.Business;

/// <summary>
/// The source of the kind <c>sample.note</c> (K-13; <c>RecordSource&lt;NoteSource&gt;()</c> in the manifest): what every module that owns a kind
/// of record brings, so that the search, reference fields and the tabs of other modules find its records. The notes are those of the actor's
/// company (the context filters by it); without <see cref="SampleModule.NotesRead"/> it finds nothing.
/// </summary>
internal sealed class NoteSource(IBizHost host, SampleDbContext db) : IRecordSource
{
    public string RecordType => SampleModule.NoteType;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct)
    {
        if (!host.Actor.Has(SampleModule.NotesRead))
        {
            return null;
        }

        var note = await db.Note.AsNoTracking().Where(n => n.AppId == id).Select(n => new { n.AppId, n.Title, n.Body }).FirstOrDefaultAsync(ct);
        return note is null ? null : Summary(note.AppId, note.Title, note.Body);
    }

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (!host.Actor.Has(SampleModule.NotesRead) || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var pattern = "%" + Like(text.Trim()) + "%";
        var notes = await db.Note.AsNoTracking()
            .Where(n => EF.Functions.ILike(n.Title, pattern, "\\"))
            .OrderBy(n => n.Title).ThenBy(n => n.Id)
            .Take(max)
            .Select(n => new { n.AppId, n.Title, n.Body })
            .ToListAsync(ct);
        return [.. notes.Select(n => Summary(n.AppId, n.Title, n.Body))];
    }

    private static RecordSummaryDto Summary(Guid id, string title, string body) =>
        new(new RecordRef(SampleModule.NoteType, id), title, FirstLine(body), "file-text");

    /// <summary>The first line of the text, at most 120 characters; null for none.</summary>
    private static string? FirstLine(string body)
    {
        var line = body.Split('\n', 2)[0].Trim();
        return line.Length == 0 ? null : line.Length > 120 ? line[..120].TrimEnd() + "\u2026" : line;
    }

    /// <summary>The text for <c>ILIKE</c> with its wildcards escaped.</summary>
    private static string Like(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
