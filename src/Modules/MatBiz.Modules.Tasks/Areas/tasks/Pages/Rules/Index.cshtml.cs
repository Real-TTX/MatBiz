using MatBiz.Modules.Tasks.Data;
using MatBiz.Modules.Tasks.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;

namespace MatBiz.Modules.Tasks.Pages.Rules;

/// <summary>The workflow rules of the tenant: which event makes which task, and how often it did.</summary>
[RequirePermission(TasksModule.Permissions.Rules)]
public sealed class IndexModel(TaskService tasks, IPlatformContext platform) : PageModelBase
{
    public TableModel Table { get; private set; } = null!;

    public bool IsFirst { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Workflow-Regeln", platform.TenantName, ("Workflow", null), ("Regeln", null));
        var rules = await tasks.RulesAsync(HttpContext.RequestAborted);
        var events = tasks.EventTypes.ToDictionary(e => e.Type, e => e.Description);
        IsFirst = rules.Count == 0;
        Table = TableModel.Of("rule-table", "Regeln", rules,
        [
            (new TableColumn("Regel"), r => Ui.NameWithSub(r.Name, $"/tasks/Rules/Edit?id={r.Id}", r.TitleTemplate)),
            (new TableColumn("Wenn"), r => Ui.NameWithSub(r.EventType, null, events.GetValueOrDefault(r.EventType) ?? "Dieses Ereignis gibt es nicht mehr.")),
            (new TableColumn("Fällig nach", HideOnPhone: true), r => r.DueInDays is { } d ? Ui.Text(d == 0 ? "sofort" : $"{d} Tagen") : Ui.None),
            (new TableColumn("Aufgaben", Numeric: true, HideOnPhone: true), r => Ui.Text(Fmt.Integer(r.RunCount))),
            (new TableColumn("Status"), r => r.IsActive ? Ui.Pill("Aktiv", "ok") : Ui.Pill("Aus", "plain")),
        ],
        r => [new RowAction("edit", "Bearbeiten", $"/tasks/Rules/Edit?id={r.Id}")]);
        Table = Table with { EmptyIcon = "zap" };
    }
}
