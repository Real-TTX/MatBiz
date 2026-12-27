using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Service;
using MatBiz.Contracts.Settings;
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
using MatBiz.Kernel.Todos;
using MatBiz.Service.Business;
using MatBiz.Service.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Service;

/// <summary>
/// The extension "Service und Wartung" (id <c>service</c>, E-09): installations at the customer with the interval of their maintenance, and service orders with hours and
/// material that become the draft of an invoice. While the module stock is on, the material of an order is held there and leaves when the order is done.
/// </summary>
public sealed class ServiceModule : BizModule
{
    /// <summary>Reading orders and installations with their prices (every default role).</summary>
    public const string Read = "service.read";

    /// <summary>Making orders, booking hours and material, finishing them, planning a maintenance; it brings <see cref="Read"/> along.</summary>
    public const string Write = "service.write";

    /// <summary>Changing installations and their intervals; it brings <see cref="Read"/> along.</summary>
    public const string Assets = "service.assets";

    /// <summary>Making invoices of done orders (with <see cref="WriteInvoices"/>); it brings <see cref="Read"/> along.</summary>
    public const string Bill = "service.bill";

    /// <summary>The right of the module invoicing to read invoices.</summary>
    public const string ReadInvoices = "invoicing.read";

    /// <summary>The right of the module invoicing to write invoices.</summary>
    public const string WriteInvoices = "invoicing.write";

    /// <summary>The feature of service orders (a feature is never the bare id of its module).</summary>
    public const string OrdersFeature = "service.orders";

    /// <summary>The feature of installations and their maintenance.</summary>
    public const string MaintenanceFeature = "service.maintenance";

    /// <summary>The number range of installations.</summary>
    public const string AssetRange = "service.asset";

    /// <summary>The number range of orders.</summary>
    public const string OrderRange = "service.order";

    /// <summary>The price of an hour without tax.</summary>
    public const string HourlyRateKey = "service.hourlyRate";

    /// <summary>How many days before its day a maintenance is due.</summary>
    public const string DueDaysKey = "service.dueDays";

    /// <summary>What <see cref="DueDaysKey"/> is until somebody changes it.</summary>
    public const int DefaultDueDays = 30;

    /// <summary>Whether due maintenances are planned by themselves.</summary>
    public const string AutoPlanKey = "service.autoPlan";

    /// <summary>The icon of the module and of an order (the wrench belongs to the production).</summary>
    public const string OrderIcon = "sliders";

    /// <summary>The icon of an installation.</summary>
    public const string AssetIcon = "server";

    /// <summary>The list of orders.</summary>
    public const string OrderPages = "/service/Orders";

    /// <summary>The list of installations.</summary>
    public const string AssetPages = "/service/Assets";

    /// <summary>The page of the tab "Serviceauftr\u00e4ge" at a contact (<c>?id=</c>).</summary>
    public const string ContactOrdersPage = OrderPages + "/Contact";

    /// <summary>The page of the tab "Anlagen" at a contact (<c>?id=</c>).</summary>
    public const string ContactAssetsPage = AssetPages + "/Contact";

    /// <summary>The page of the tab "Serviceauftrag" at an invoice (<c>?id=</c>).</summary>
    public const string InvoicePage = OrderPages + "/Invoice";

    public override string Id => ModuleIds.Service;

    public override string Icon => OrderIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 610;

    public override IReadOnlyList<string> Requires => [ModuleIds.Contacts, ModuleIds.Invoicing];

    public override IReadOnlyList<string> Uses => [ModuleIds.Items, ModuleIds.Stock];

    public override void Describe(ModuleBuilder module) => module
        .Database<ServiceDbContext>()
        .Right(Read, "service.Right.Read", RightLevel.Viewer)
        .Right(Write, "service.Right.Write", RightLevel.Staff, includes: [Read])
        .Right(Assets, "service.Right.Assets", RightLevel.Manager, includes: [Read])
        .Right(Bill, "service.Right.Bill", RightLevel.Manager, "service.Right.Bill.Hint", includes: [Read])
        .Menu(
            new MenuEntry("service.Menu.Orders", OrderPages, OrderIcon, Read, Order: 7),
            new MenuEntry("service.Menu.Assets", AssetPages, AssetIcon, Read, Order: 8))
        .Create("service.New", OrderPages + "/Edit", OrderIcon, Write, order: 610)
        .Feature(OrdersFeature)
        .Feature(MaintenanceFeature)
        .NumberRange(AssetRange, "service.Range.Asset", "A-{NNNNN}")
        .NumberRange(OrderRange, "service.Range.Order", "S-{NNNNN}")
        .Setting(new SettingDefinition(HourlyRateKey, "service.Setting.HourlyRate", SettingType.Number) { Default = "0", Min = 0, Max = 100000, HintKey = "service.Setting.HourlyRate.Hint" })
        .Setting(new SettingDefinition(DueDaysKey, "service.Setting.DueDays", SettingType.Number) { Default = "30", Min = 0, Max = 365, HintKey = "service.Setting.DueDays.Hint" })
        .Setting(new SettingDefinition(AutoPlanKey, "service.Setting.AutoPlan", SettingType.Bool) { Default = "false", HintKey = "service.Setting.AutoPlan.Hint" })
        .Event<ServiceOrderEvent>(ServiceEvents.Created, 1, "service.Event.Created")
        .Event<ServiceOrderEvent>(ServiceEvents.Updated, 1, "service.Event.Updated")
        .Event<ServiceOrderEvent>(ServiceEvents.Completed, 1, "service.Event.Completed")
        .Event<ServiceOrderEvent>(ServiceEvents.Billed, 1, "service.Event.Billed", Bill)
        .On<ServiceStockHandler>(ServiceEvents.Updated)
        .On<ServiceStockHandler>(ServiceEvents.Completed)
        .On<ServiceStockHandler>(ModuleEvents.Enabled)
        .On<ServiceBillingHandler>(InvoicingEvents.InvoiceIssued)
        .On<ServiceBillingHandler>(InvoicingEvents.InvoiceCancelled)
        .On<ServiceBillingHandler>(DocumentEvents.Deleted)
        .CustomFields(ServiceNames.OrderRecord, "service.Fields.Order")
        .CustomFields(ServiceNames.AssetRecord, "service.Fields.Asset")
        .RecordType(ServiceNames.OrderRecord, "service.Record.Order", OrderIcon, OrderPages + "/Details?id={id}", Read)
        .RecordType(ServiceNames.AssetRecord, "service.Record.Asset", AssetIcon, AssetPages + "/Details?id={id}", Read)
        .RecordSource<ServiceOrderSource>()
        .RecordSource<AssetSource>()
        .RecordContacts<ServiceOrderContacts>(ServiceNames.OrderRecord)
        .RecordTabs<ContactAssetsTab>()
        .RecordTabs<ContactOrdersTab>()
        .RecordTabs<InvoiceOrderTab>()
        .Tile<MaintenanceTile>()
        .Job<ServiceJob>(ServiceJob.Every);

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new ServiceScope(
            sp, sp.GetRequiredService<ServiceDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<ServiceModule>>()));
        services.AddScoped(sp => new ServiceStock(sp.GetRequiredService<ServiceScope>(), sp.GetRequiredService<ILogger<ServiceStock>>()));
        services.AddScoped(sp => new AssetService(sp.GetRequiredService<ServiceScope>(), sp.GetRequiredService<ILogger<AssetService>>()));
        services.AddScoped(sp => new ServiceOrderService(sp.GetRequiredService<ServiceScope>(), sp.GetRequiredService<ServiceStock>()));
        services.AddScoped(sp => new ServiceBillingService(sp.GetRequiredService<ServiceScope>(), sp.GetRequiredService<ServiceOrderService>()));
        services.AddList(OrderList.Id, OrderPages, (sp, ct) => sp.GetRequiredService<ServiceOrderService>().ListDefinitionAsync(null, ct));
        services.AddList(AssetList.Id, AssetPages, (sp, ct) => sp.GetRequiredService<AssetService>().ListDefinitionAsync(null, ct));
        services.AddTodoSource<MaintenanceTodoSource>();
        services.AddDemoData<ServiceDemo>();
    }

    /// <summary>What happened to the invoices while the module was off is made up for, and the stock holds the material of open orders again.</summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        // whoever switched the module on need not be allowed to read invoices
        using (context.Services.GetRequiredService<IBizHost>().RunAs(BizActor.System(context.CompanyId)))
        {
            await context.Services.GetRequiredService<ServiceBillingService>().CatchUpAsync(ct);
            await context.Services.GetRequiredService<ServiceStock>().CatchUpAsync(ct);
        }
    }
}
