using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using MatBiz.Subscriptions.Business;
using MatBiz.Subscriptions.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Subscriptions;

/// <summary>
/// Subscriptions (id <c>subscriptions</c>, E-04): a template makes an invoice on each of its dates, issues it and sends it when it says so, and may stand for a
/// contract with a term. The invoices are documents of the module invoicing, made and issued through the document core only.
/// </summary>
public sealed class SubscriptionsModule : BizModule
{
    /// <summary>Reading subscriptions and their runs (every default role).</summary>
    public const string Read = "subscriptions.read";

    /// <summary>Making, changing, starting, pausing, cancelling and ending them.</summary>
    public const string Write = "subscriptions.write";

    /// <summary>Making the invoice of a date by hand.</summary>
    public const string Run = "subscriptions.run";

    /// <summary>How many days before a date people are told; 0 for never.</summary>
    public const string NoticeDaysKey = "subscriptions.noticeDays";

    /// <summary>How many days before the end of a contract people are told; 0 for never.</summary>
    public const string ContractNoticeDaysKey = "subscriptions.contractNoticeDays";

    /// <summary>Whether a new subscription issues its invoices by itself.</summary>
    public const string AutoIssueKey = "subscriptions.autoIssueDefault";

    /// <summary>Whether a new subscription sends its invoices by itself.</summary>
    public const string AutoSendKey = "subscriptions.autoSendDefault";

    /// <summary>The icon of the module and of a subscription.</summary>
    public const string SubscriptionIcon = "refresh";

    /// <summary>The list.</summary>
    public const string Pages = "/subscriptions";

    /// <summary>The form of the head and the lines.</summary>
    public const string EditPage = Pages + "/Edit";

    /// <summary>A subscription (<c>?id=</c>, or <c>?run=</c> for the one of a run).</summary>
    public const string DetailsPage = Pages + "/Details";

    /// <summary>The page of the tab at a contact (<c>?id=</c>).</summary>
    public const string ContactPage = Pages + "/Contact";

    public override string Id => ModuleIds.Subscriptions;

    public override string Icon => SubscriptionIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 36;

    public override IReadOnlyList<string> Requires => [ModuleIds.Invoicing];

    public override IReadOnlyList<string> Uses => [ModuleIds.Items, ModuleIds.Payments];

    public override void Describe(ModuleBuilder module) => module
        .Database<SubscriptionsDbContext>()
        .Right(Read, "subscriptions.Right.Read", RightLevel.Viewer)
        .Right(Write, "subscriptions.Right.Write", RightLevel.Staff)
        .Right(Run, "subscriptions.Right.Run", RightLevel.Staff)
        .Menu(new MenuEntry("subscriptions.Menu", Pages, SubscriptionIcon, Read, Order: 36))
        .Create("subscriptions.New", EditPage, SubscriptionIcon, Write, order: 45)
        .Setting(new SettingDefinition(NoticeDaysKey, "subscriptions.Setting.NoticeDays", SettingType.Number)
        {
            Default = "3", Min = 0, Max = 30, HintKey = "subscriptions.Setting.NoticeDays.Hint",
        })
        .Setting(new SettingDefinition(ContractNoticeDaysKey, "subscriptions.Setting.ContractNoticeDays", SettingType.Number)
        {
            Default = "30", Min = 0, Max = 365, HintKey = "subscriptions.Setting.ContractNoticeDays.Hint",
        })
        .Setting(new SettingDefinition(AutoIssueKey, "subscriptions.Setting.AutoIssue", SettingType.Bool) { Default = "true", HintKey = "subscriptions.Setting.AutoIssue.Hint" })
        .Setting(new SettingDefinition(AutoSendKey, "subscriptions.Setting.AutoSend", SettingType.Bool) { Default = "false", HintKey = "subscriptions.Setting.AutoSend.Hint" })
        .Event<SubscriptionEvent>(SubscriptionsEvents.Created, 1, "subscriptions.Event.Created")
        .Event<SubscriptionEvent>(SubscriptionsEvents.Updated, 1, "subscriptions.Event.Updated")
        .Event<SubscriptionEvent>(SubscriptionsEvents.Ended, 1, "subscriptions.Event.Ended")
        .Event<SubscriptionNoticeEvent>(SubscriptionsEvents.Upcoming, 1, "subscriptions.Event.Upcoming")
        .Event<SubscriptionNoticeEvent>(SubscriptionsEvents.Expiring, 1, "subscriptions.Event.Expiring")
        .Event<SubscriptionRunEvent>(SubscriptionsEvents.RunCreated, 1, "subscriptions.Event.RunCreated", SubscriptionScope.ReadInvoices)
        .Event<SubscriptionRunEvent>(SubscriptionsEvents.RunFailed, 1, "subscriptions.Event.RunFailed", Read)
        .RecordType(SubscriptionsNames.SubscriptionRecord, "subscriptions.Record.Subscription", SubscriptionIcon, DetailsPage + "?id={id}", Read)
        .RecordSource<SubscriptionSource>()
        .RecordType(SubscriptionsNames.RunRecord, "subscriptions.Record.Run", SubscriptionIcon, DetailsPage + "?run={id}", Read)
        .RecordSource<RunSource>()
        .RecordActions<InvoiceSubscriptionAction>()
        .RecordTabs<ContactSubscriptionsTab>()
        .Tile<RevenueTile>()
        .Job<SubscriptionScheduler>(SubscriptionScheduler.Every);

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new SubscriptionScope(
            sp, sp.GetRequiredService<SubscriptionsDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<SubscriptionsModule>>()));
        services.AddScoped(sp => new SubscriptionService(sp.GetRequiredService<SubscriptionScope>()));
        services.AddScoped(sp => new SubscriptionRunner(sp.GetRequiredService<SubscriptionScope>(), sp.GetRequiredService<ILogger<SubscriptionRunner>>()));
        services.AddTodoSource<SubscriptionTodoSource>();
        services.AddTodoSource<ShortenedTodoSource>();
        services.AddSingleton(new ListSource(SubscriptionList.Id, Pages, (sp, _) => Task.FromResult(
            sp.GetRequiredService<IBizHost>().Actor.Has(Read) ? sp.GetRequiredService<SubscriptionService>().ListDefinition() : null)));
        services.AddDemoData<SubscriptionsDemo>();
    }

    /// <summary>What was due while the module was off is not made up for: every subscription goes on with its next date from today.</summary>
    public override Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Services.GetRequiredService<SubscriptionRunner>().CatchUpNothingAsync(ct);
    }
}
