using MatBiz.Modules.Stock.Api;
using MatBiz.Modules.Stock.Data;
using MatBiz.Modules.Stock.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Stock;

/// <summary>
/// Lager &amp; Warenwirtschaft: the stock of every article (goods) per warehouse, a journal of every movement, reorder points, inventory counts and
/// transfers. Goods arrive with the goods receipts of purchasing and leave with the completed orders of sales; confirmed orders reserve their
/// quantities. All of it from events (version 1), each booked once; an article that falls below its reorder point is an event of its own.
/// </summary>
public sealed class StockModule : MatBizModule
{
    public const string ModuleId = "stock";

    public override string Id => ModuleId;

    public override string Name => "Lager";

    public override string Description => "Bestände je Lager, Bewegungen, Meldebestände, Inventur und Reservierungen.";

    public override string Version => "1.0.0";

    public override string Icon => "layers";

    public static class Permissions
    {
        public const string Read = "stock.read";
        public const string Book = "stock.book";
        public const string Manage = "stock.manage";
        public const string Export = "stock.export";
    }

    public static class Events
    {
        public const string MovementBooked = "stock.movement.booked";
        public const string LevelLow = "stock.level.low";
    }

    public static class Settings
    {
        public const string BookSales = "bookSales";
        public const string BookPurchasing = "bookPurchasing";
        public const string BookProduction = "bookProduction";
    }

    /// <summary>The events of other modules this module books and keeps its read model from (all of them can be delivered again: each is booked once).</summary>
    public static readonly string[] SourceEvents =
    [
        "products.product.created", "products.product.updated", "products.product.deleted",
        "purchasing.goods.received",
        "sales.order.confirmed", "sales.order.completed", "sales.order.cancelled",
        "production.order.completed",
    ];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Bestände ansehen", "Bestände, Bewegungen und Lager sehen.", PlatformRole.User)
            .Permission(Permissions.Book, "Bestände buchen", "Zugänge, Abgänge, Umbuchungen und Inventur buchen.", PlatformRole.User)
            .Permission(Permissions.Manage, "Lager verwalten", "Lager anlegen und Meldebestände festlegen.")
            .Permission(Permissions.Export, "Bestände exportieren", "Bestände als CSV herunterladen.", PlatformRole.User)

            .Event<MovementEventPayload>(Events.MovementBooked, 1, "Eine Lagerbewegung wurde gebucht.")
            .Event<LowStockPayload>(Events.LevelLow, 1, "Ein Artikel ist unter seinen Meldebestand gefallen.")

            .Setting(new SettingDefinition(Settings.BookPurchasing, "Wareneingänge des Einkaufs buchen", SettingType.Bool) { Default = "true", Group = "Automatik" })
            .Setting(new SettingDefinition(Settings.BookSales, "Abgeschlossene Aufträge abbuchen, bestätigte reservieren", SettingType.Bool) { Default = "true", Group = "Automatik" })
            .Setting(new SettingDefinition(Settings.BookProduction, "Abgeschlossene Fertigungsaufträge buchen (Komponenten ab, Fertigprodukt zu)", SettingType.Bool) { Default = "true", Group = "Automatik" })

            .Menu("Artikel & Lager", 20,
                new MenuEntry("Bestände", "/stock", "layers", Permissions.Read),
                new MenuEntry("Lagerbewegungen", "/stock/Movements", "history", Permissions.Read),
                new MenuEntry("Lagerorte", "/stock/Warehouses", "building", Permissions.Manage))

            .Database<StockDbContext>(StockDbContext.SchemaName)
            .DashboardTile<StockTile>();

        foreach (var type in SourceEvents)
        {
            module.On<StockBooker>(type);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<StockService>();
        services.AddScoped<IExportSource, StockExport>();
        services.AddScoped<IProductStock, ProductStockSource>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => StockApi.Map(api);
}
