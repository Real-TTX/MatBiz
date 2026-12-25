using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Transfer;
using MatBiz.Production.Business;
using MatBiz.Production.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Production;

/// <summary>
/// Production (id <c>production</c>, E-08): what an article is made of, and orders that turn its components into it. The stock is written only through
/// <c>IStockBooking</c>; serial numbers and batches come from whatever module extends the lines.
/// </summary>
public sealed class ProductionModule : BizModule
{
    /// <summary>Seeing orders and bills of materials (every default role).</summary>
    public const string Read = "production.read";

    /// <summary>Making orders, working on them, reporting what is done, taking it back.</summary>
    public const string Write = "production.write";

    /// <summary>Changing bills of materials.</summary>
    public const string Boms = "production.boms";

    /// <summary>The feature a client asks for before it shows orders.</summary>
    public const string OrdersFeature = "production.orders";

    /// <summary>The range of the numbers of orders.</summary>
    public const string OrderRange = "production.order";

    /// <summary>Whether what is done is booked in the stock, and what open orders need is held there.</summary>
    public const string BookStock = "production.bookStock";

    /// <summary>Whether nothing is reported as done while a component is missing.</summary>
    public const string RequireComponents = "production.requireComponents";

    /// <summary>The icon of the module.</summary>
    public const string ProductionIcon = "wrench";

    /// <summary>The icon of bills of materials.</summary>
    public const string BomIcon = "network";

    /// <summary>The list of orders.</summary>
    public const string Pages = "/production";

    /// <summary>An order (<c>?id=</c>).</summary>
    public const string DetailsPage = Pages + "/Details";

    /// <summary>The form of an order.</summary>
    public const string EditPage = Pages + "/Edit";

    /// <summary>The list of bills of materials.</summary>
    public const string BomsPage = Pages + "/Boms";

    /// <summary>The bill of an article (<c>?id=</c> the article).</summary>
    public const string BomEditPage = BomsPage + "/Edit";

    /// <summary>The tab "St\u00fcckliste" at an article.</summary>
    public const string ItemBomPage = Pages + "/ItemBom";

    /// <summary>The tab "Fertigung" at an article.</summary>
    public const string ItemOrdersPage = Pages + "/ItemOrders";

    public override string Id => ModuleIds.Production;

    public override string Icon => ProductionIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Goods;

    public override int Order => 34;

    public override IReadOnlyList<string> Requires => [ModuleIds.Items, ModuleIds.Stock];

    /// <summary>The numbers of components and articles (E-02).</summary>
    public override IReadOnlyList<string> Uses => [ModuleIds.Tracking];

    public override void Describe(ModuleBuilder module) => module
        .Database<ProductionDbContext>()
        .Right(Read, "production.Right.Read", RightLevel.Viewer)
        .Right(Write, "production.Right.Write", RightLevel.Staff)
        .Right(Boms, "production.Right.Boms", RightLevel.Manager)
        .Menu(
            new MenuEntry("production.Menu.Orders", Pages, ProductionIcon, Read, Order: 34),
            new MenuEntry("production.Menu.Boms", BomsPage, BomIcon, Read, Order: 35))
        .Create("production.New", EditPage, ProductionIcon, Write, order: 230)
        .Feature(OrdersFeature)
        .NumberRange(OrderRange, "production.Range.Order", "FA-{NNNNN}")
        .Setting(new SettingDefinition(BookStock, "production.Setting.BookStock", SettingType.Bool) { Default = "true", HintKey = "production.Setting.BookStock.Hint" })
        .Setting(new SettingDefinition(RequireComponents, "production.Setting.RequireComponents", SettingType.Bool) { Default = "false", HintKey = "production.Setting.RequireComponents.Hint" })
        .Event<ProductionOrderEvent>(ProductionEvents.Created, 1, "production.Event.Created")
        .Event<ProductionOrderEvent>(ProductionEvents.Updated, 1, "production.Event.Updated")
        .Event<ProductionOrderEvent>(ProductionEvents.Started, 1, "production.Event.Started")
        .Event<ProductionOrderEvent>(ProductionEvents.Produced, 1, "production.Event.Produced")
        .Event<ProductionOrderEvent>(ProductionEvents.Completed, 1, "production.Event.Completed")
        .Event<ProductionOrderEvent>(ProductionEvents.Reversed, 1, "production.Event.Reversed")
        .Event<ProductionOrderEvent>(ProductionEvents.Cancelled, 1, "production.Event.Cancelled")
        .On<ProductionStockHandler>(ProductionEvents.Created)
        .On<ProductionStockHandler>(ProductionEvents.Updated)
        .On<ProductionStockHandler>(ProductionEvents.Started)
        .On<ProductionStockHandler>(ProductionEvents.Produced)
        .On<ProductionStockHandler>(ProductionEvents.Completed)
        .On<ProductionStockHandler>(ProductionEvents.Reversed)
        .On<ProductionStockHandler>(ProductionEvents.Cancelled)
        .RecordType(ProductionNames.OrderRecord, "production.Record.Order", ProductionIcon, DetailsPage + "?id={id}", Read)
        .RecordSource<ProductionOrderSource>()
        .RecordTabs<ItemProductionTabs>()
        .Tile<ProductionTile>()
        .ExportSource<ProductionExport>()
        .Job<ProductionJob>(ProductionJob.Every);

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new ProductionScope(sp));
        services.AddScoped(sp => new BomService(sp.GetRequiredService<ProductionScope>()));
        services.AddScoped(sp => new ProductionStock(sp.GetRequiredService<ProductionScope>(), sp.GetRequiredService<ILogger<ProductionStock>>()));
        services.AddScoped(sp => new ProductionOrderService(
            sp.GetRequiredService<ProductionScope>(), sp.GetRequiredService<ProductionStock>(), sp.GetRequiredService<ILogger<ProductionOrderService>>()));
        services.AddScoped(sp => new ProductionStockHandler(sp.GetRequiredService<ProductionStock>()));
        services.AddScoped(sp => new ProductionJob(sp.GetRequiredService<ProductionStock>()));
        services.AddNumberUsage<ProductionNumberUsage>();
        services.AddSingleton(new ListSource(ProductionLists.Orders, Pages, (sp, _) => Task.FromResult(
            sp.GetRequiredService<IBizHost>().Actor.Has(Read) ? sp.GetRequiredService<ProductionOrderService>().ListDefinition() : null)));
        services.AddSingleton(new ListSource(BomService.ListId, BomsPage, (sp, _) => Task.FromResult(
            sp.GetRequiredService<IBizHost>().Actor.Has(Read) ? sp.GetRequiredService<BomService>().ListDefinition() : null)));
        services.AddChangeRecords<ProductionOrderChangeRecords>();
        services.AddChangeRecords<BomChangeRecords>();
        services.AddDemoData<ProductionDemo>();
    }

    /// <summary>What open orders need is held again, and what was not booked yet is: while the module was off nobody told the stock (K-07 delivers no event later).</summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        using (context.Services.GetRequiredService<IBizHost>().RunAs(BizActor.System(context.CompanyId)))
        {
            await context.Services.GetRequiredService<ProductionStock>().CatchUpAsync(ct);
        }
    }
}
