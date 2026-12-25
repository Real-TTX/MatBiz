using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Transfer;
using MatBiz.Projects.Business;
using MatBiz.Projects.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Projects;

/// <summary>
/// The extension "Projekte und Zeiten" (id <c>projects</c>, E-05): projects with a budget of hours and money, the hours people book on them (by hand or with a stopwatch)
/// and the invoice drafts made of those hours. The invoices are documents of the module invoicing; without it hours are booked all the same.
/// </summary>
public sealed class ProjectsModule : BizModule
{
    /// <summary>Reading projects with the sums of their hours (every default role).</summary>
    public const string Read = "projects.read";

    /// <summary>Making and changing projects, seeing what they cost, and reading and correcting the hours of everybody; it brings <see cref="Read"/> along.</summary>
    public const string Write = "projects.write";

    /// <summary>Booking one's own hours: enough for the own week, the stopwatch and the names of the projects to choose from.</summary>
    public const string Book = "projects.book";

    /// <summary>Making invoices of hours; it is there only while the module invoicing is on.</summary>
    public const string Bill = "projects.bill";

    /// <summary>Taking hours out as a CSV file.</summary>
    public const string Export = "projects.export";

    /// <summary>The feature of projects and hours (a feature is never the bare id of its module).</summary>
    public const string ProjectsFeature = "projects.projects";

    /// <summary>The feature of billing; it is there only while the module invoicing is on.</summary>
    public const string BillingFeature = "projects.billing";

    /// <summary>The number range of the projects.</summary>
    public const string NumberRange = "projects.project";

    /// <summary>The price of an hour without tax for projects without their own.</summary>
    public const string HourlyRateKey = "projects.hourlyRate";

    /// <summary>From how many percent of a budget people are told; 0 for never.</summary>
    public const string BudgetWarnKey = "projects.budgetWarnPercent";

    /// <summary>How hours become lines of an invoice (<see cref="TimeGrouping"/>).</summary>
    public const string GroupingKey = "projects.billingGrouping";

    /// <summary>The icon of the module and of a project.</summary>
    public const string ProjectIcon = "briefcase";

    /// <summary>The icon of hours (the clock belongs to the working time of the staff).</summary>
    public const string TimeIcon = "progress-play";

    /// <summary>The list.</summary>
    public const string Pages = "/projects";

    /// <summary>A project (<c>?id=</c>).</summary>
    public const string DetailsPage = Pages + "/Details";

    /// <summary>The form of a project.</summary>
    public const string EditPage = Pages + "/Edit";

    /// <summary>The hours of the one who is signed in.</summary>
    public const string TimesPage = Pages + "/Times";

    /// <summary>The hours of everybody.</summary>
    public const string AllTimesPage = Pages + "/Times/All";

    /// <summary>The page of the tab at a contact (<c>?id=</c>).</summary>
    public const string ContactPage = Pages + "/Contact";

    public override string Id => ModuleIds.Projects;

    public override string Icon => ProjectIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 600;

    public override IReadOnlyList<string> Requires => [ModuleIds.Contacts];

    public override IReadOnlyList<string> Uses => [ModuleIds.Invoicing, ModuleIds.Items];

    public override void Describe(ModuleBuilder module) => module
        .Database<ProjectsDbContext>()
        .Right(Read, "projects.Right.Read", RightLevel.Viewer)
        .Right(Write, "projects.Right.Write", RightLevel.Manager, "projects.Right.Write.Hint", includes: [Read])
        .Right(Book, "projects.Right.Book", RightLevel.Staff)
        .Right(Bill, "projects.Right.Bill", RightLevel.Manager, withModule: ModuleIds.Invoicing)
        .Right(Export, "projects.Right.Export", RightLevel.Manager)
        .Menu(
            new MenuEntry("projects.Menu.Projects", Pages, ProjectIcon, Read, Order: 5),
            new MenuEntry("projects.Menu.Times", TimesPage, TimeIcon, Book, Order: 6))
        .Create("projects.New", EditPage, ProjectIcon, Write, order: 600)
        .Feature(ProjectsFeature)
        .Feature<BillingCondition>(BillingFeature)
        .NumberRange(NumberRange, "projects.Range", "P-{NNNNN}")
        .Setting(new SettingDefinition(HourlyRateKey, "projects.Setting.HourlyRate", SettingType.Number) { Default = "0", Min = 0, Max = 100000, HintKey = "projects.Setting.HourlyRate.Hint" })
        .Setting(new SettingDefinition(BudgetWarnKey, "projects.Setting.BudgetWarn", SettingType.Number) { Default = "80", Min = 0, Max = 200, HintKey = "projects.Setting.BudgetWarn.Hint" })
        .Setting(new SettingDefinition(GroupingKey, "projects.Setting.Grouping", SettingType.Select)
        {
            Default = nameof(TimeGrouping.PerPerson),
            Options = [.. Enum.GetValues<TimeGrouping>().Select(g => new SettingOption(g.ToString(), "projects.Grouping." + g))],
        })
        .Event<ProjectEvent>(ProjectsEvents.Created, 1, "projects.Event.Created")
        .Event<ProjectEvent>(ProjectsEvents.Updated, 1, "projects.Event.Updated")
        .Event<ProjectEvent>(ProjectsEvents.Completed, 1, "projects.Event.Completed")
        .Event<ProjectBilledEvent>(ProjectsEvents.Billed, 1, "projects.Event.Billed", Bill)
        .Event<TimeEvent>(ProjectsEvents.TimeBooked, 1, "projects.Event.TimeBooked", Write)
        .Event<BudgetEvent>(ProjectsEvents.BudgetReached, 1, "projects.Event.BudgetReached", Write)
        .On<BillingHandler>(InvoicingEvents.InvoiceIssued)
        .On<BillingHandler>(InvoicingEvents.InvoiceCancelled)
        .On<BillingHandler>(DocumentEvents.Deleted)
        .On<BillingHandler>(ModuleEvents.Enabled)
        .CustomFields(ProjectsNames.ProjectRecord, "projects.Fields.Project")
        .RecordType(ProjectsNames.ProjectRecord, "projects.Record.Project", ProjectIcon, DetailsPage + "?id={id}", Read)
        .RecordSource<ProjectSource>()
        .RecordTabs<ContactProjectsTab>()
        .ExportSource<TimeExport>()
        .Tile<HoursTile>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new ProjectScope(
            sp, sp.GetRequiredService<ProjectsDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<ProjectsModule>>()));
        services.AddScoped(sp => new ProjectService(sp.GetRequiredService<ProjectScope>(), sp.GetRequiredService<INumbers>(), sp.GetRequiredService<ICustomFields>()));
        services.AddScoped(sp => new TimeService(sp.GetRequiredService<ProjectScope>()));
        services.AddScoped(sp => new TimerService(sp.GetRequiredService<ProjectScope>(), sp.GetRequiredService<TimeService>()));
        services.AddScoped(sp => new ProjectBillingService(sp.GetRequiredService<ProjectScope>()));
        services.AddList(ProjectList.Id, Pages, (sp, ct) => sp.GetRequiredService<ProjectService>().ListDefinitionAsync(null, ct));
        services.AddList(TimeList.Id, AllTimesPage, (sp, ct) => sp.GetRequiredService<TimeService>().ListDefinitionAsync(null, ct));
        services.AddDemoData<ProjectsDemo>();
    }

    /// <summary>What happened to the invoices while the module was off is made up for.</summary>
    public override Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Services.GetRequiredService<ProjectBillingService>().CatchUpAsync(ct);
    }
}
