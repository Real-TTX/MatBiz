using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Transfer;
using MatBiz.Stock.Business;
using MatBiz.Stock.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Stock;

/// <summary>
/// Stock and locations (id <c>stock</c>, W-01): what is there of every item at every location, a journal that never changes, what confirmed orders
/// hold, reorder levels, transfers and stocktakes. Other modules read it through <see cref="IStockReader"/> and book through
/// <see cref="IStockBooking"/>; the orders of the module sales book themselves through their events.
/// </summary>
public sealed class StockModule : BizModule
{
    /// <summary>Seeing stocks, movements, reservations and stocktakes (every default role).</summary>
    public const string Read = StockRights.Read;

    /// <summary>Booking receipts, issues, transfers and counts, stocktakes included.</summary>
    public const string Book = "stock.book";

    /// <summary>Setting reorder levels, changing locations.</summary>
    public const string Manage = "stock.manage";

    /// <summary>Exporting the list of stocks.</summary>
    public const string Export = "stock.export";

    /// <summary>The feature a client asks for before it shows stocks.</summary>
    public const string LevelsFeature = "stock.levels";

    /// <summary>Whether confirmed orders hold goods and completed ones book them out.</summary>
    public const string BookSales = "stock.bookSales";

    /// <summary>Whether goods receipts of the module purchasing bring their goods in (W-03).</summary>
    public const string BookPurchasing = "stock.bookPurchasing";

    /// <summary>What takes the goods of an order out of the stock: its delivery notes or the completed order, never both.</summary>
    public const string IssueOn = "stock.issueOn";

    /// <summary>The value of <see cref="IssueOn"/>: the issued delivery note (W-02, the default).</summary>
    public const string IssueOnDelivery = "delivery";

    /// <summary>The value of <see cref="IssueOn"/>: the completed order.</summary>
    public const string IssueOnOrder = "order";

    /// <summary>How the stock is valued; there is one way.</summary>
    public const string Valuation = "stock.valuation";

    /// <summary>The value of <see cref="Valuation"/>: the moving average.</summary>
    public const string ValuationAverage = "average";

    /// <summary>The kind of record of the stock of an item at a location.</summary>
    public const string LevelType = "stock.level";

    /// <summary>The kind of record of the reorder level of an item.</summary>
    public const string ItemSettingType = "stock.setting";

    /// <summary>The kind of record of a line of the journal.</summary>
    public const string MovementType = "stock.movement";

    /// <summary>The kind of record of a location.</summary>
    public const string LocationType = "stock.location";

    /// <summary>The kind of record of a stocktake.</summary>
    public const string StocktakeType = "stock.stocktake";

    /// <summary>The kind of record of an item in the module items.</summary>
    public const string ItemType = "items.item";

    /// <summary>The event of the module items for an item that was changed.</summary>
    public const string ItemUpdatedEvent = "items.item.updated";

    /// <summary>The icon of the module.</summary>
    public const string StockIcon = "box";

    public override string Id => ModuleIds.Stock;

    public override string Icon => StockIcon;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Goods;

    public override int Order => 30;

    public override IReadOnlyList<string> Requires => [ModuleIds.Items];

    /// <summary>The orders whose goods are held and booked out, and the purchase orders of W-03.</summary>
    public override IReadOnlyList<string> Uses => [ModuleIds.Sales, ModuleIds.Purchasing];

    public override void Describe(ModuleBuilder module) => module
        .Database<StockDbContext>()
        .Provides<IStockReader, StockReader>()
        .Provides<IStockBooking, StockBookingService>()
        .Provides<IStockJournal, StockJournal>()
        .Right(Read, "stock.Right.Read", RightLevel.Viewer)
        .Right(Book, "stock.Right.Book", RightLevel.Staff)
        .Right(Manage, "stock.Right.Manage", RightLevel.Manager)
        .Right(Export, "stock.Right.Export", RightLevel.Staff)
        .Menu(new MenuEntry("stock.Menu.Stock", "/stock", StockIcon, Read, Order: 30))
        .Create("stock.New.Receipt", "/stock/Book", StockIcon, Book, order: 210)
        .Feature(LevelsFeature)
        .Setting(new SettingDefinition(BookSales, "stock.Setting.BookSales", SettingType.Bool)
        {
            Default = "true",
            HintKey = "stock.Setting.BookSales.Hint",
            Group = "stock.Setting.Group.Orders",
        })
        .Setting(new SettingDefinition(IssueOn, "stock.Setting.IssueOn", SettingType.Select)
        {
            Default = IssueOnDelivery,
            Options = [new SettingOption(IssueOnDelivery, "stock.Setting.IssueOn.Delivery"), new SettingOption(IssueOnOrder, "stock.Setting.IssueOn.Order")],
            Group = "stock.Setting.Group.Orders",
        })
        .Setting(new SettingDefinition(BookPurchasing, "stock.Setting.BookPurchasing", SettingType.Bool)
        {
            Default = "true",
            HintKey = "stock.Setting.BookPurchasing.Hint",
            Group = "stock.Setting.Group.Purchasing",
        })
        .Setting(new SettingDefinition(Valuation, "stock.Setting.Valuation", SettingType.Select)
        {
            Default = ValuationAverage,
            Options = [new SettingOption(ValuationAverage, "stock.Setting.Valuation.Average")],
            Group = "stock.Setting.Group.Value",
        })
        .Event<StockMovementEvent>(StockEvents.MovementBooked, 1, "stock.Event.MovementBooked")
        .Event<StockLowEvent>(StockEvents.LevelLow, 1, "stock.Event.LevelLow")
        .On<StockEventHandler>(SalesEvents.OrderConfirmed)
        .On<StockEventHandler>(SalesEvents.OrderCompleted)
        .On<StockEventHandler>(SalesEvents.OrderCancelled)
        .On<DeliveryHandler>(SalesEvents.DeliveryIssued)
        .On<DeliveryHandler>(SalesEvents.DeliveryCancelled)
        .On<GoodsReceiptHandler>(PurchasingEvents.GoodsReceived)
        .On<GoodsReceiptHandler>(PurchasingEvents.GoodsReversed)
        .On<StockItemHandler>(ItemUpdatedEvent)
        .On<StockModuleHandler>(ModuleEvents.Enabled)
        .On<StockModuleHandler>(ModuleEvents.Disabled)
        .RecordType(LocationType, "stock.Record.Location", "pin", "/stock/Locations/Edit?id={id}", Manage)
        .RecordSource<LocationSource>()
        .RecordType(StocktakeType, "stock.Record.Stocktake", "list-checks", "/stock/Stocktakes/Edit?id={id}", Read)
        .RecordSource<StocktakeSource>()
        .RecordTabs<ItemStockTab>()
        .Tile<StockTile>()
        .ExportSource<StockExport>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new StockContext(sp));
        services.AddScoped(sp => new StockService(sp.GetRequiredService<StockContext>()));
        services.AddScoped(sp => new LocationService(sp.GetRequiredService<StockContext>()));
        services.AddScoped(sp => new StocktakeService(sp.GetRequiredService<StockContext>()));
        services.AddScoped(sp => new OrderStock(sp.GetRequiredService<StockContext>(), sp.GetRequiredService<IDocuments>()));
        services.AddScoped(sp => new StockReader(sp.GetRequiredService<StockContext>()));
        services.AddScoped(sp => new StockBookingService(sp.GetRequiredService<StockContext>()));
        services.AddScoped(sp => new StockJournal(sp.GetRequiredService<StockContext>(), sp.GetRequiredService<IDocuments>()));
        services.AddScoped(sp => new StockEventHandler(sp.GetRequiredService<OrderStock>()));
        services.AddScoped(sp => new DeliveryHandler(sp.GetRequiredService<OrderStock>()));
        services.AddScoped(sp => new GoodsStock(sp.GetRequiredService<StockContext>()));
        services.AddScoped(sp => new GoodsReceiptHandler(sp.GetRequiredService<GoodsStock>()));
        services.AddScoped(sp => new StockItemHandler(sp.GetRequiredService<OrderStock>()));
        services.AddScoped(sp => new StockModuleHandler(sp.GetRequiredService<OrderStock>(), sp.GetRequiredService<StockBookingService>()));
        services.AddList(StockLists.Levels, "/stock", (sp, ct) => sp.GetRequiredService<StockService>().ListDefinitionAsync(ct));
        services.AddList(StockLists.Movements, "/stock/Movements", (sp, ct) => sp.GetRequiredService<StockService>().MovementDefinitionAsync(ct));
        services.AddList(StockLists.Stocktakes, "/stock/Stocktakes", (sp, ct) => sp.GetRequiredService<StocktakeService>().ListDefinitionAsync(ct));
        services.AddChangeRecords<LevelChangeRecords>();
        services.AddChangeRecords<SettingChangeRecords>();
        services.AddChangeRecords<MovementChangeRecords>();
        services.AddChangeRecords<LocationChangeRecords>();
        services.AddChangeRecords<StocktakeChangeRecords>();
        services.AddDemoData<StockDemo>();
    }

    /// <summary>
    /// The reservations of the confirmed orders anew: while the module was off nobody told it about them (K-07 delivers no event later). It works as
    /// the system of the company, because whoever switches modules need not read orders.
    /// </summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        using (context.Services.GetRequiredService<IBizHost>().RunAs(BizActor.System(context.CompanyId)))
        {
            await context.Services.GetRequiredService<OrderStock>().RebuildAsync(ct);

            // a module that was switched off right before the stock never reached it: its goods are let go of now
            await context.Services.GetRequiredService<StockBookingService>().ReleaseAsync(ct);
        }
    }
}
