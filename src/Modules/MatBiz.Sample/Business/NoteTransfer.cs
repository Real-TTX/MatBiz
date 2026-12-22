using System.Globalization;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Sample;
using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Sample.Business;

/// <summary>
/// Notes from CSV files (K-21; <c>ImportTarget&lt;NoteImport&gt;()</c> in the manifest): what every module that takes its records from a file brings.
/// A row goes through <see cref="SampleService"/>, the same rules as the page and the API: the test run through <c>ValidateAsync</c>, the import
/// through <c>SaveAsync</c> (with the event of a saved note).
/// </summary>
public sealed class NoteImport(SampleService notes) : IImportTarget
{
    /// <summary>The target and the source of the notes.</summary>
    public const string Type = "sample.notes";

    string IImportTarget.Type => Type;

    public string LabelKey => "sample.List.Title";

    public string Permission => SampleModule.NotesWrite;

    public Task<IReadOnlyList<ImportField>> FieldsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ImportField>>(
    [
        new ImportField("title", "sample.Column.Title", Required: true, HintKey: "sample.Import.Title.Hint", Aliases: ["Name", "Subject", "Betreff"]),
        new ImportField("body", "sample.Column.Body", Aliases: ["Body", "Note"]),
    ]);

    public Task<ImportRowResult> ValidateAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct) =>
        ImportRows.RunAsync(
            async () =>
            {
                await notes.ValidateAsync(Input(row), ct);
                return null;
            },
            FieldOf);

    public Task<ImportRowResult> ImportAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct) =>
        ImportRows.RunAsync(async () => (await notes.SaveAsync(Input(row), revision: null, ct)).Id, FieldOf);

    private static SampleNoteInput Input(IReadOnlyDictionary<string, string?> row) =>
        new(null, row.GetValueOrDefault("title") ?? string.Empty, row.GetValueOrDefault("body"));

    /// <summary>The import field of a property of <see cref="SampleNoteInput"/>.</summary>
    private static string? FieldOf(string? property) => property switch
    {
        nameof(SampleNoteInput.Title) => "title",
        nameof(SampleNoteInput.Body) => "body",
        _ => null,
    };
}

/// <summary>
/// Notes as a CSV file (K-21; <c>ExportSource&lt;NoteExport&gt;()</c> in the manifest), from the list of notes: an export from the page of the list
/// takes its search, filter and sort. Title, text and the last change in the person's time zone.
/// </summary>
public sealed class NoteExport(SampleService notes, IBizHost host) : IExportSource
{
    string IExportSource.Type => NoteImport.Type;

    public string LabelKey => "sample.List.Title";

    public string Permission => SampleModule.NotesExport;

    public string? ListId => SampleService.ListId;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(["sample.Column.Title", "sample.Column.Body", "sample.Column.Updated"]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var zone = Zone(host.Actor.TimeZone);
        await foreach (var note in notes.ExportAsync(query ?? ListRequest.Default, ct))
        {
            var updated = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(note.Updated, DateTimeKind.Utc), zone);
            yield return [note.Title, note.Body, updated.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)];
        }
    }

    private static TimeZoneInfo Zone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}
