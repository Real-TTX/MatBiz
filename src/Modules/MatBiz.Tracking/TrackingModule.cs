using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using MatBiz.Tracking.Business;
using MatBiz.Tracking.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tracking;

/// <summary>
/// Serial numbers and batches (id <c>tracking</c>, E-02): which pieces came in, where they lie and to whom they went. The stock books as before, this module follows its
/// journal; the numbers are named at the lines of goods receipts and delivery notes, or afterwards.
/// </summary>
public sealed class TrackingModule : BizModule
{
    /// <summary>The feature a client asks for.</summary>
    public const string TrackingFeature = "tracking.numbers";

    /// <summary>How many days before a best before date people are told.</summary>
    public const string WarnDaysKey = "tracking.warnDays";

    /// <summary>The default of <see cref="WarnDaysKey"/>.</summary>
    public const int WarnDaysDefault = 30;

    /// <summary>Whether a batch whose date is over may not leave with a document.</summary>
    public const string BlockExpiredKey = "tracking.blockExpired";

    /// <summary>Whether what expires first is proposed first.</summary>
    public const string SuggestEarliestKey = "tracking.suggestEarliest";

    /// <summary>The kind of record of an item in the module items.</summary>
    public const string ItemType = "items.item";

    /// <summary>The kind of record of how an item is tracked.</summary>
    public const string SetupType = "tracking.setup";

    /// <summary>The icon of the module and of a serial number.</summary>
    public const string SerialIcon = "list-ordered";

    /// <summary>The icon of a batch.</summary>
    public const string BatchIcon = "layers";

    /// <summary>The list of batches.</summary>
    public const string BatchPage = "/tracking/Batches";

    /// <summary>A batch (<c>?id=</c>).</summary>
    public const string BatchDetailsPage = BatchPage + "/Details";

    /// <summary>The list of serial numbers.</summary>
    public const string SerialPage = "/tracking/Serials";

    /// <summary>A serial number (<c>?id=</c>).</summary>
    public const string SerialDetailsPage = SerialPage + "/Details";

    /// <summary>The movements that wait for their numbers.</summary>
    public const string OpenPage = "/tracking/Open";

    /// <summary>What expires soon.</summary>
    public const string ExpiringPage = "/tracking/Expiring";

    /// <summary>The page of the tab at an item (<c>?id=</c>).</summary>
    public const string ItemPage = "/tracking/Item";

    public override string Id => ModuleIds.Tracking;

    public override string Icon => SerialIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Goods;

    public override int Order => 38;

    public override IReadOnlyList<string> Requires => [ModuleIds.Stock];

    public override IReadOnlyList<string> Uses => [ModuleIds.Sales, ModuleIds.Purchasing, ModuleIds.Production];

    public override void Describe(ModuleBuilder module) => module
        .Database<TrackingDbContext>()
        .Provides<ITrackingReader, TrackingReader>()
        .Right(TrackingRights.Read, "tracking.Right.Read", RightLevel.Viewer)
        .Right(TrackingRights.Write, "tracking.Right.Write", RightLevel.Staff)
        .Right(TrackingRights.Block, "tracking.Right.Block", RightLevel.Manager)
        .Menu(new MenuEntry("tracking.Menu", BatchPage, SerialIcon, TrackingRights.Read, Order: 38))
        .Feature(TrackingFeature)
        .Setting(new SettingDefinition(WarnDaysKey, "tracking.Setting.WarnDays", SettingType.Number)
        {
            Default = "30", Min = 0, Max = TrackingSetupService.MaxWarnDays, HintKey = "tracking.Setting.WarnDays.Hint",
        })
        .Setting(new SettingDefinition(BlockExpiredKey, "tracking.Setting.BlockExpired", SettingType.Bool) { Default = "true", HintKey = "tracking.Setting.BlockExpired.Hint" })
        .Setting(new SettingDefinition(SuggestEarliestKey, "tracking.Setting.SuggestEarliest", SettingType.Bool) { Default = "true", HintKey = "tracking.Setting.SuggestEarliest.Hint" })
        .Event<TrackingNumberEvent>(TrackingEvents.BatchCreated, 1, "tracking.Event.BatchCreated", TrackingRights.Read)
        .Event<TrackingNumberEvent>(TrackingEvents.BatchBlocked, 1, "tracking.Event.BatchBlocked", TrackingRights.Read)
        .Event<TrackingNumberEvent>(TrackingEvents.BatchExpiring, 1, "tracking.Event.BatchExpiring", TrackingRights.Read)
        .Event<TrackingNumberEvent>(TrackingEvents.SerialRegistered, 1, "tracking.Event.SerialRegistered", TrackingRights.Read)
        .On<MovementHandler>(StockEvents.MovementBooked)
        .On<DeliveryClaimHandler>(SalesEvents.DeliveryIssued)
        .On<DeliveryClaimHandler>(SalesEvents.DeliveryCancelled)
        .RecordType(TrackingNames.BatchRecord, "tracking.Record.Batch", BatchIcon, BatchDetailsPage + "?id={id}", TrackingRights.Read)
        .RecordSource<BatchSource>()
        .RecordType(TrackingNames.SerialRecord, "tracking.Record.Serial", SerialIcon, SerialDetailsPage + "?id={id}", TrackingRights.Read)
        .RecordSource<SerialSource>()
        .RecordTabs<ItemTrackingTab>()
        .LineExtension<TrackingLineExtension>()
        .DocumentValidator<TrackingDocumentValidator>()
        .Tile<ExpiringTile>()
        .Job<TrackingJob>(TrackingJob.Every);

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new TrackingScope(
            sp, sp.GetRequiredService<TrackingDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<TrackingModule>>()));
        services.AddScoped(sp => new LineClaims(sp.GetRequiredService<TrackingScope>()));
        services.AddScoped(sp => new JournalFollower(sp.GetRequiredService<TrackingScope>(), sp.GetRequiredService<LineClaims>(), sp.GetRequiredService<ILogger<JournalFollower>>()));
        services.AddScoped(sp => new TrackingReader(sp.GetRequiredService<TrackingScope>()));
        services.AddScoped(sp => new TrackingSetupService(sp.GetRequiredService<TrackingScope>(), sp.GetRequiredService<JournalFollower>(), sp.GetRequiredService<LineClaims>()));
        services.AddChangeRecords<SetupChangeRecords>();
        services.AddScoped(sp => new BatchService(sp.GetRequiredService<TrackingScope>()));
        services.AddScoped(sp => new SerialService(sp.GetRequiredService<TrackingScope>()));
        services.AddScoped(sp => new AssignmentService(sp.GetRequiredService<TrackingScope>(), sp.GetRequiredService<JournalFollower>(), sp.GetRequiredService<LineClaims>()));
        services.AddScoped(sp => new TraceService(sp.GetRequiredService<TrackingScope>()));
        services.AddTodoSource<OpenTodoSource>();
        services.AddSingleton(new ListSource(TrackingLists.BatchList, BatchPage, async (sp, ct) =>
            sp.GetRequiredService<IBizHost>().Actor.Has(TrackingRights.Read) ? await sp.GetRequiredService<BatchService>().ListDefinitionAsync(ct: ct) : null));
        services.AddSingleton(new ListSource(TrackingLists.SerialList, SerialPage, async (sp, ct) =>
            sp.GetRequiredService<IBizHost>().Actor.Has(TrackingRights.Read) ? await sp.GetRequiredService<SerialService>().ListDefinitionAsync(ct: ct) : null));
        services.AddDemoData<TrackingSetupDemo>();
        services.AddDemoData<TrackingDemo>();
    }

    /// <summary>The stock went on while the module was off: its journal is read from where the module stopped, and what delivery notes claim is looked through.</summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await context.Services.GetRequiredService<JournalFollower>().CatchUpAllAsync(ct);
        await context.Services.GetRequiredService<LineClaims>().FollowAllAsync(ct);
    }
}
