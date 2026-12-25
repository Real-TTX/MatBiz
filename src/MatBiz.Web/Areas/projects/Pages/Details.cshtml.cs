using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Projects.Pages;

/// <summary>A project (<c>/projects/Details?id=</c>) with the tabs overview, milestones, hours and, for who bills them, billing.</summary>
[RequireRight(ProjectsModule.Read)]
public sealed class DetailsModel(
    ProjectService projects,
    TimeService times,
    ProjectBillingService billing,
    ICustomFields fields,
    AuditTrail audit,
    ICompanyReader companies,
    IRecordContributions contributions,
    IBizHost host) : ProjectPageModel(host)
{
    public const string OverviewTab = "overview";

    public const string MilestonesTab = "milestones";

    public const string TimesTab = "times";

    public const string BillingTab = "billing";

    /// <summary>The most entries the tab of the hours shows; the list has all of them.</summary>
    public const int Rows = 50;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    /// <summary>The name of a new milestone.</summary>
    [BindProperty]
    public string? Name { get; set; }

    /// <summary>Its day.</summary>
    [BindProperty]
    public DateOnly? DueDate { get; set; }

    public ProjectDto Project { get; private set; } = null!;

    /// <summary>The currency of the company.</summary>
    public string Currency { get; private set; } = string.Empty;

    /// <summary>Today in the company: a milestone before it is late.</summary>
    public DateOnly Today { get; private set; }

    public RecordTabsModel Tabs { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplayDto> CustomValues { get; private set; } = [];

    public PageResult<AuditEntryDto>? History { get; private set; }

    public PageResult<TimeEntryDto>? Times { get; private set; }

    public IReadOnlyList<BillingRunDto> Runs { get; private set; } = [];

    /// <summary>Whether the hours of others are shown too.</summary>
    public bool SeesEverybody => times.SeesEverybody;

    /// <summary>Whether money is shown.</summary>
    public bool SeesMoney => projects.SeesMoney;

    /// <summary>Whether the one who acts may bill hours.</summary>
    public bool MayBill => billing.MayBill;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(() => ShowAsync(ct), BackTo(ProjectsModule.Pages));

    /// <summary>Adds a milestone.</summary>
    public Task<IActionResult> OnPostMilestoneAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            // the project adds it once; only one that is gone again has used up its id
            return await MakeAsync(
                async () =>
                {
                    await projects.AddMilestoneAsync(Id, new MilestoneInput(Name, DueDate) { Id = ChosenId }, ct);
                    return Redirect(ProjectView.Details(Id, MilestonesTab));
                },
                _ => Task.FromResult<IActionResult?>(null));
        },
        ex =>
        {
            AddError(ex.Field, Said(ex));
            Tab = MilestonesTab;
            return ShowAsync(ct);
        });

    /// <summary>Marks a milestone as reached or open again.</summary>
    public Task<IActionResult> OnPostToggleAsync(Guid milestone, CancellationToken ct) => TryAsync(
        async () =>
        {
            await projects.ToggleMilestoneAsync(Id, milestone, ct);
            return Redirect(ProjectView.Details(Id, MilestonesTab));
        },
        BackTo(ProjectView.Details(Id, MilestonesTab)));

    /// <summary>Removes a milestone.</summary>
    public Task<IActionResult> OnPostRemoveAsync(Guid milestone, CancellationToken ct) =>
        DoAsync(() => projects.RemoveMilestoneAsync(Id, milestone, ct), Text.T("projects.Flash.MilestoneRemoved"), ProjectView.Details(Id, MilestonesTab));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await projects.GetAsync(Id, ct) is not { } project)
        {
            return NotFound();
        }

        Project = project;
        Currency = (await companies.CurrentAsync(ct)).Currency;
        Today = await times.TodayAsync(ct);
        NewKey();

        // a module that is off keeps what was billed, but shows no more of it
        var bills = SeesMoney && Has("invoicing.read") && billing.IsAvailable;
        Tab = Tab is MilestonesTab or TimesTab || (Tab == BillingTab && bills) ? Tab : OverviewTab;
        RecordTabDto Own(string key, string icon, int? count = null) => new(key, Text.T("projects.Tab." + key), icon, ProjectView.Details(Id, key == OverviewTab ? null : key), count);
        var record = new RecordRef(ProjectsNames.ProjectRecord, Id);
        List<RecordTabDto> tabs = [Own(OverviewTab, "info"), Own(MilestonesTab, "list-checks", project.MilestoneCount == 0 ? null : project.MilestoneCount), Own(TimesTab, "clock")];
        if (bills)
        {
            tabs.Add(Own(BillingTab, "dollar"));
        }

        Tabs = await RecordView.TabsAsync(contributions, record, tabs, Tab, ct);
        switch (Tab)
        {
            case OverviewTab:
                CustomValues = await fields.DisplayAsync(ProjectsNames.ProjectRecord, project.CustomFields?.GetRawText(), ct);
                History = await audit.HistoryAsync(record, ct: ct);
                break;
            case TimesTab:
                Times = await times.ListAsync(
                    new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [TimeList.ProjectFilter] = Id.ToString("D") } }, ct);
                break;
            case BillingTab:
                Runs = await billing.RunsAsync(Id, ct);
                break;
        }

        return Page();
    }
}
