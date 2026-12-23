using MatBiz.Automation.Business;
using MatBiz.Automation.Data;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Automation;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Automation;

/// <summary>
/// The extension "Automatisierung" (id <c>automation</c>, E-14): a company makes rules "when an event comes (trigger) and its data fit
/// (conditions), MatBiz does something (actions)": a point of "Zu erledigen", a mail, a call of a webhook or a state that a module brings
/// (<see cref="IAutomationAction"/>). Each rule runs once per event, every run is in the protocol. The core of the rules comes from the workflow
/// rules of generation 2's module "Aufgaben". Off until a company switches it on; it requires and uses no other module.
/// </summary>
public sealed class AutomationModule : BizModule
{
    /// <summary>The right to see the rules and their protocol.</summary>
    public const string Read = "automation.read";

    /// <summary>The right to make, change, switch and delete rules and to run a failed run again; whoever has it hears of a paused rule.</summary>
    public const string Manage = "automation.manage";

    /// <summary>The feature the client sees while the module is on.</summary>
    public const string Feature = "automation.rules";

    /// <summary>The setting: more runs of one rule in an hour switch it off.</summary>
    public const string MaxRunsPerHour = "automation.maxRunsPerHour";

    /// <summary>The setting: finished runs are removed after so many days.</summary>
    public const string KeepRunsDays = "automation.keepRunsDays";

    /// <summary>The default of <see cref="MaxRunsPerHour"/>.</summary>
    public const int DefaultMaxRunsPerHour = 500;

    /// <summary>The default of <see cref="KeepRunsDays"/>.</summary>
    public const int DefaultKeepRunsDays = 90;

    public override string Id => ModuleIds.Automation;

    // "zap" of the plan is not in MatUi's sprite: "activity" is the closest
    public override string Icon => "activity";

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 800;

    public override void Describe(ModuleBuilder module) => module
        .Database<AutomationDbContext>()
        .Right(Read, "automation.Right.Read", RightLevel.Manager)
        .Right(Manage, "automation.Right.Manage", RightLevel.Manager)
        .Menu(new MenuEntry("automation.Menu.Rules", "/automation", "activity", Read, Order: 10))
        .Create("automation.New", "/automation/Edit", "activity", Manage, order: 800)
        .Feature(Feature)
        .Setting(new SettingDefinition(MaxRunsPerHour, "automation.Setting.MaxRunsPerHour", SettingType.Number)
        {
            Default = DefaultMaxRunsPerHour.ToString(System.Globalization.CultureInfo.InvariantCulture),
            HintKey = "automation.Setting.MaxRunsPerHour.Hint",
            Min = 1,
            Max = 100000,
        })
        .Setting(new SettingDefinition(KeepRunsDays, "automation.Setting.KeepRunsDays", SettingType.Number)
        {
            Default = DefaultKeepRunsDays.ToString(System.Globalization.CultureInfo.InvariantCulture),
            HintKey = "automation.Setting.KeepRunsDays.Hint",
            Min = 1,
            Max = 3650,
        })
        .Event<RuleFailedEvent>(AutomationEvents.Failed, AutomationEvents.Version, "automation.Event.Failed")
        .Event<RulePausedEvent>(AutomationEvents.Paused, AutomationEvents.Version, "automation.Event.Paused")
        .On<RuleRunner>("*")
        .Job<RunCleanup>(TimeSpan.FromHours(6));

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new RuleEngine(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<AutomationDbContext>(),
            sp.GetServices<IAutomationAction>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<ISecretProtector>(),
            sp.GetRequiredService<ICompanyReader>(),
            sp.GetRequiredService<IRecordLinks>(),
            sp.GetRequiredService<IModuleSettings<AutomationModule>>(),
            sp.GetRequiredService<ITodoSink>(),
            sp.GetRequiredService<IWebhookQueue>()));
        services.AddScoped(sp => new RuleService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<AutomationDbContext>(),
            sp.GetRequiredService<RuleEngine>(),
            sp.GetRequiredService<IEventCatalog>(),
            sp.GetRequiredService<ISecretProtector>(),
            sp.GetRequiredService<ICompanyReader>(),
            sp.GetRequiredService<ITodoSink>(),
            sp.GetRequiredService<IWebhookQueue>()));
        services.AddScoped(sp => new RuleRunService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<AutomationDbContext>(),
            sp.GetRequiredService<RuleEngine>(),
            sp.GetRequiredService<ICompanyReader>(),
            sp.GetRequiredService<IEventCatalog>(),
            sp.GetRequiredService<IWebhookQueue>()));
        services.AddAutomationAction<TodoAction>();
        services.AddAutomationAction<MailAction>();
        services.AddAutomationAction<WebhookAction>();
        services.AddAutomationAction<TodoCloseAction>();
        services.AddScoped<IWebhookOrigin, RuleDeliveries>();
        services.AddDemoData<AutomationDemo>();
    }

    /// <summary>
    /// Switched on in a company (again): its active rules handle the events from now on, nothing of the time the module was off is caught up,
    /// and the brake starts a new count.
    /// </summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var now = context.Services.GetRequiredService<IBizHost>().Clock.GetUtcNow().UtcDateTime;
        await context.Services.GetRequiredService<AutomationDbContext>().Rule
            .Where(r => r.IsActive)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ActiveSince, now), ct);
    }
}
