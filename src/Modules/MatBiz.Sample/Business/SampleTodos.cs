using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Todos;

namespace MatBiz.Sample.Business;

/// <summary>
/// The sample's source of "Zu erledigen" (K-17), what every module's source looks like: one point per note without text ("Notiz … ausfüllen"),
/// under the stable key <c>sample.note.empty:&lt;id&gt;</c>, visible with the right to write notes, with a button to the note; the points of
/// notes that have a text now are resolved.
/// </summary>
public sealed class SampleTodos(SampleService notes) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "note.empty";

    /// <summary>The key of a note's point.</summary>
    public static string KeyOf(Guid note) => "sample.note.empty:" + note.ToString("D");

    public string Module => ModuleIds.Sample;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var empty = (await notes.ListAsync(ct)).Where(n => string.IsNullOrWhiteSpace(n.Body)).ToList();
        foreach (var note in empty)
        {
            await sink.RaiseAsync(
                new TodoSignal(KeyOf(note.Id), Module, Kind, "sample.Todo.Empty")
                {
                    Args = [note.Title],
                    Record = new RecordRef(SampleService.RecordType, note.Id),
                    ActionKey = "sample.Todo.Fill",
                    ActionHref = "/sample/Edit?id=" + note.Id.ToString("D"),
                    Icon = "file-text",
                    Permission = SampleModule.NotesWrite,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, [.. empty.Select(n => KeyOf(n.Id))], ct);
    }
}
