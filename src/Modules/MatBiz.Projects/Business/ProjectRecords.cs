using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Projects.Business;

/// <summary>Projects as a kind of record (K-13): found by number, name and customer.</summary>
internal sealed class ProjectSource(IBizHost host, ProjectService projects) : IRecordSource
{
    public string RecordType => ProjectsNames.ProjectRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await projects.GetAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await projects.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(ProjectsModule.Read);

    private RecordSummaryDto Summary(ProjectDto found) => new(
        new RecordRef(RecordType, found.Id),
        found.Name,
        string.Join(" \u00b7 ", new[] { found.Number, found.ContactName }.Where(p => !string.IsNullOrEmpty(p))),
        ProjectsModule.ProjectIcon);
}

/// <summary>The names of what the module adds to other records.</summary>
public static class ProjectTabs
{
    /// <summary>The key of the tab "Projekte" at a contact.</summary>
    public const string Contact = "projects.contact";

    /// <summary>The kind of record of the module contacts.</summary>
    public const string ContactType = "contacts.contact";
}

/// <summary>The tab "Projekte" at a contact, with the number of those that take hours.</summary>
internal sealed class ContactProjectsTab(IBizHost host, ProjectService projects) : IRecordTabs
{
    public string RecordType => ProjectTabs.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!host.Actor.Has(ProjectsModule.Read))
        {
            return [];
        }

        var count = (await projects.SummaryAsync(record.Id, ct)).Projects;
        return
        [
            new RecordTabDto(
                ProjectTabs.Contact, Text.In(host.Actor.Language, "projects.Tab.Contact"), ProjectsModule.ProjectIcon, ProjectsModule.ContactPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count),
        ];
    }
}

/// <summary>"Offene Stunden" on "Heute" (K-18): billable hours on no invoice, what they are worth, and how many projects are over their budget.</summary>
internal sealed class HoursTile(ProjectService projects) : ITile
{
    public string Id => "projects.hours";

    public string? Permission => ProjectsModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 460;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var summary = await projects.SummaryAsync(null, ct);
        var note = summary.UnbilledValue is > 0m and var value
            ? context.Text("projects.Tile.Value", context.Money(value))
            : summary.Projects == 1 ? context.Text("projects.Tile.Projects.One") : context.Text("projects.Tile.Projects", context.Number(summary.Projects));
        return new TileDto(Id, TileKind.Kpi, context.Text("projects.Tile.Hours"))
        {
            Icon = ProjectsModule.ProjectIcon,
            Href = ProjectsModule.Pages + (summary.OverBudget > 0 ? "?budget=" + ProjectList.Over : "?budget=" + ProjectList.Unbilled),
            Kpi = new KpiTile(
                context.Number(summary.UnbilledHours) + "\u00a0h",
                Note: note,
                Pill: summary.OverBudget == 0 ? null : summary.OverBudget == 1 ? context.Text("projects.Tile.Over.One") : context.Text("projects.Tile.Over", context.Number(summary.OverBudget)),
                PillTone: summary.OverBudget == 0 ? TileTone.None : TileTone.Warn)
            {
                RawValue = summary.UnbilledHours,
            },
        };
    }
}

/// <summary>Hours as a CSV file (K-21), as in the list: without <see cref="ProjectsModule.Write"/> only one's own.</summary>
internal sealed class TimeExport(IBizHost host, TimeService times) : IExportSource
{
    string IExportSource.Type => TimeList.Id;

    public string LabelKey => "projects.Times.Title";

    public string Permission => ProjectsModule.Export;

    public string? ListId => TimeList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
    [
        "projects.Column.Date", "projects.Column.Project", "projects.Column.ProjectName", "projects.Column.Person", "projects.Column.Hours", "projects.Column.Billable", "projects.Column.Description",
    ]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        var language = host.Actor.Language;
        await foreach (var t in times.ExportAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                t.WorkDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), t.ProjectNumber, t.ProjectName, t.PersonName, t.Hours.ToString("0.00", CultureInfo.InvariantCulture),
                Text.In(language, t.Billable ? "projects.Yes" : "projects.No"), t.Description,
            ];
        }
    }
}
