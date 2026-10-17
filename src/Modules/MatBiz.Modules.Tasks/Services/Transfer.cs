using System.Runtime.CompilerServices;
using MatBiz.Modules.Tasks.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Tasks.Services;

/// <summary>All tasks of the tenant as a table, with the names of the people they are given to.</summary>
public sealed class TaskExport(TasksDbContext db, IUserDirectory users, IRecordLinks links) : IExportSource
{
    public string Type => "tasks.tasks";

    public string Label => "Aufgaben";

    public string ModuleId => TasksModule.ModuleId;

    /// <summary>Reading is enough: the tasks have no export right of their own.</summary>
    public string Permission => TasksModule.Permissions.Read;

    public IReadOnlyList<string> Columns { get; } = ["Titel", "Status", "Priorität", "Fällig", "Zuständig", "Bezug", "Erledigt", "Schlagwörter", "Beschreibung"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var tasks = await db.TaskItem.AsNoTracking().OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenBy(t => t.Id).ToListAsync(ct);
        var names = await users.NamesAsync(tasks.Select(t => t.AssigneeUserId).OfType<long>(), ct);
        foreach (var t in tasks)
        {
            yield return [t.Title, Labels.Of(t.Status), Labels.Of(t.Priority), t.DueDate is { } d ? Fmt.Date(d) : null,
                t.AssigneeUserId is { } a ? names.GetValueOrDefault(a) : null,
                t.ReferenceType is null ? null : References.Describe(links, t.ReferenceType, t.ReferenceId, t.ReferenceLabel),
                t.CompletedDate is { } c ? Fmt.Moment(c) : null, string.Join(", ", t.Tags), t.Description];
        }
    }
}
