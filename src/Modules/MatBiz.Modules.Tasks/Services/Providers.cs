using MatBiz.Modules.Tasks.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;
using TaskStatus = MatBiz.Modules.Tasks.Data.TaskStatus;

namespace MatBiz.Modules.Tasks.Services;

/// <summary>The tile of the dashboard: my open tasks, and how many of them are overdue (then it warns).</summary>
public sealed class TaskTile(TasksDbContext db, IPlatformContext platform, TimeProvider clock) : IDashboardTile
{
    public string? Permission => TasksModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var me = platform.UserId;
        var today = Fmt.Today(clock);
        var mine = db.TaskItem.Where(t => t.AssigneeUserId == me && t.Status != TaskStatus.Done && t.Status != TaskStatus.Cancelled);
        var open = await mine.CountAsync(ct);
        var overdue = await mine.CountAsync(t => t.DueDate < today, ct);
        var dueToday = await mine.CountAsync(t => t.DueDate == today, ct);
        var note = overdue > 0 ? $"{Fmt.Integer(overdue)} überfällig · {Fmt.Integer(dueToday)} heute fällig" : $"{Fmt.Integer(dueToday)} heute fällig";
        return new DashboardTileValue("Meine offenen Aufgaben", Fmt.Integer(open), note, "check-square", "/tasks?wer=ich", overdue > 0 ? "warn" : null, Order: 5);
    }
}

/// <summary>The global search finds tasks by title and by the name of the record they are about.</summary>
public sealed class TaskSearch(TasksDbContext db) : ISearchProvider
{
    public string Title => "Aufgaben";

    public string? Permission => TasksModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var pattern = SqlLike.Contains(text);
        var rows = await db.TaskItem.AsNoTracking()
            .Where(t => EF.Functions.ILike(t.Title, pattern, "\\") || (t.ReferenceLabel != null && EF.Functions.ILike(t.ReferenceLabel, pattern, "\\")))
            .OrderBy(t => t.Status == TaskStatus.Done || t.Status == TaskStatus.Cancelled).ThenBy(t => t.DueDate)
            .Take(max)
            .Select(t => new { t.Id, t.Title, t.Status, t.DueDate })
            .ToListAsync(ct);
        return [.. rows.Select(t => new SearchHit(t.Title, Labels.Of(t.Status) + (t.DueDate is { } d ? " · fällig " + Fmt.Date(d) : ""), "/tasks/Details?id=" + t.Id, "check-square"))];
    }
}
