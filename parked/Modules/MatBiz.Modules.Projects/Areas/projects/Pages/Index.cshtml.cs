using MatBiz.Modules.Projects.Data;
using MatBiz.Modules.Projects.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Projects.Pages;

/// <summary>The projects: status, customer, dates, the hours used of the budget.</summary>
[RequirePermission(ProjectsModule.Permissions.Read)]
public sealed class IndexModel(ProjectService projects, IPlatformContext platform, ICustomFields customFields, ILookups lookups) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(ProjectsModule.Permissions.Write);

    public async Task OnGetAsync()
    {
        Head("Projekte", platform.TenantName, ("Projekte", null));
        var result = await ListBuilder.RunAsync(projects.Query().Include(p => p.TimeEntries).Include(p => p.Milestones), Request,
            await Spec.WithCustomFieldsAsync(ProjectsModule.Records.Project, p => p.CustomValues, customFields, lookups, HttpContext.RequestAborted), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("project-table", "Projekte", result.Items,
        [
            (new TableColumn("Projekt"), p => Ui.NameWithSub(p.Name, $"/projects/Details?id={p.Id}", p.Number + (p.CustomerName is null ? "" : " · " + p.CustomerName))),
            (new TableColumn("Zeitraum", HideOnPhone: true), p => Ui.TextOrNone(Fmt.Period(p.StartDate, p.EndDate))),
            (new TableColumn("Stunden", Numeric: true), p =>
            {
                var progress = ProjectService.ProgressOf(p);
                var text = p.BudgetHours is { } budget ? $"{Fmt.Number(progress.BookedHours, 1)} / {Fmt.Number(budget, 0)} h" : $"{Fmt.Number(progress.BookedHours, 1)} h";
                return progress.Used is > 100 ? Ui.Pill(text, "error") : progress.Used is > 80 ? Ui.Pill(text, "warn") : Ui.Text(text);
            }),
            (new TableColumn("Status"), p => Ui.Pill(Labels.Of(p.Status), Labels.Tone(p.Status))),
        ],
        p => CanWrite
            ? [new RowAction("eye", "Öffnen", $"/projects/Details?id={p.Id}"), new RowAction("edit", "Bearbeiten", $"/projects/Edit?id={p.Id}")]
            : [new RowAction("eye", "Öffnen", $"/projects/Details?id={p.Id}")]);
        Table = Table with { EmptyIcon = "briefcase" };
    }

    private static readonly ListSpec<Project> Spec = new()
    {
        Id = "projects",
        Action = "/projects",
        Label = "Projekte",
        Noun = "Projekte",
        SearchPlaceholder = "Name, Nummer oder Kunde …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(p => EF.Functions.ILike(p.Name, like) || EF.Functions.ILike(p.Number, like) || (p.CustomerName != null && EF.Functions.ILike(p.CustomerName, like)));
        },
        Filters =
        [
            new FilterSpec<Project>("stand", "Stand", [new("laufend", "Geplant oder laufend"), new("fertig", "Abgeschlossen oder abgebrochen")],
                (q, v) => v == "fertig"
                    ? q.Where(p => p.Status == ProjectStatus.Completed || p.Status == ProjectStatus.Cancelled)
                    : q.Where(p => p.Status == ProjectStatus.Planned || p.Status == ProjectStatus.Active || p.Status == ProjectStatus.OnHold)),
            new FilterSpec<Project>("status", "Status", ListBuilder.EnumOptions<ProjectStatus>(Labels.Of), (q, v) => q.Where(p => p.Status == Enum.Parse<ProjectStatus>(v))),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<Project>, bool, IOrderedQueryable<Project>>)>
        {
            ["number"] = ("Nummer", (q, d) => d ? q.OrderBy(p => p.Number) : q.OrderByDescending(p => p.Number)),
            ["name"] = ("Name", (q, d) => d ? q.OrderByDescending(p => p.Name) : q.OrderBy(p => p.Name)),
            ["end"] = ("Ende", (q, d) => d ? q.OrderByDescending(p => p.EndDate) : q.OrderBy(p => p.EndDate == null).ThenBy(p => p.EndDate)),
        },
        DefaultSort = "number",
    };
}
