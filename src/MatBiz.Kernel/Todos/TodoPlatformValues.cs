using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Todos;

/// <summary>
/// "Zu erledigen" for the platform (C-01): the tile <c>openTodos</c> (open points over every active company) and the widget <c>todos</c> (one
/// row per module with its count, own points together). Kinds and counts only: no title, no name of a customer, no amount.
/// </summary>
internal sealed class TodoPlatformValues(IBizHost host, KernelDbContext db, IModules modules) : IPlatformStateSource, IPlatformListSource
{
    /// <summary>The key of the tile.</summary>
    public const string Tile = "openTodos";

    /// <summary>The id of the widget.</summary>
    public const string Widget = "todos";

    private const string OwnKey = "";

    public string Module => string.Empty;

    public string Id => Widget;

    public string LabelKey => "todos.Platform.Widget";

    public string Icon => "list-checks";

    public string Url => TodoServices.MenuEntry.Href;

    public async Task<IReadOnlyList<PlatformValue>> ReadAsync(CancellationToken ct = default)
    {
        var groups = await CountAsync(ct);
        long open = groups.Sum(g => g.Open);
        var due = groups.Sum(g => g.Due);
        return [new PlatformValue(Tile, "todos.Platform.Open", PlatformValueKinds.Number, "list-checks", open) { Level = due > 0 ? "warn" : null }];
    }

    async Task<IReadOnlyList<PlatformListRow>> IPlatformListSource.ReadAsync(CancellationToken ct) =>
        [.. (await CountAsync(ct))
            .OrderByDescending(g => g.Due).ThenByDescending(g => g.Open).ThenBy(g => g.Module, StringComparer.Ordinal)
            .Select(g => new PlatformListRow("todos.Platform.Row", g.Open)
            {
                SubtitleKey = g.Module == OwnKey ? "todos.Platform.Own" : g.Module + ".Module.Name",
                Icon = "list-checks",
                Url = Url,
                Level = g.Due > 0 ? "warn" : null,
            })];

    /// <summary>The open points of every active company by module (own points under an empty module), with how many of them are due.</summary>
    private async Task<List<(string Module, int Open, int Due)>> CountAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(host.Clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(BizActor.DefaultTimeZone)).DateTime);
        var counts = new Dictionary<string, (int Open, int Due)>(StringComparer.Ordinal);
        var companies = await db.Set<Company>().AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        foreach (var company in companies)
        {
            var on = modules.On(company).Select(m => m.Id).Append(KernelManifest.ModuleId).ToList();
            using (host.RunAs(BizActor.System(company)))
            {
                var rows = await db.Set<Todo>().AsNoTracking()
                    .Where(t => t.State == TodoState.Open && (t.Module == null || on.Contains(t.Module)))
                    .GroupBy(t => t.Module)
                    .Select(g => new { Module = g.Key, Open = g.Count(), Due = g.Count(t => t.DueDate != null && t.DueDate <= today) })
                    .ToListAsync(ct);
                foreach (var row in rows)
                {
                    var key = row.Module ?? OwnKey;
                    var before = counts.GetValueOrDefault(key);
                    counts[key] = (before.Open + row.Open, before.Due + row.Due);
                }
            }
        }

        return [.. counts.Select(c => (c.Key, c.Value.Open, c.Value.Due))];
    }
}
