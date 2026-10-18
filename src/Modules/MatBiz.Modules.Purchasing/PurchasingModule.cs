using MatBiz.Modules.Purchasing.Api;
using MatBiz.Modules.Purchasing.Data;
using MatBiz.Modules.Purchasing.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Purchasing;

/// <summary>
/// Einkauf: purchase orders to the suppliers of the module "suppliers", with their prices and article numbers and the articles of "products" (all
/// known from events, in read models of this module), the way from a draft to the goods that arrived (goods receipts, also in parts), a print
/// view. Each receipt is an event with the articles and quantities: the stock module books them.
/// </summary>
public sealed class PurchasingModule : MatBizModule
{
    public const string ModuleId = "purchasing";

    public override string Id => ModuleId;

    public override string Name => "Einkauf";

    public override string Description => "Bestellungen bei Lieferanten mit Wareneingang.";

    public override string Version => "1.0.0";

    public override string Icon => "building";

    public static class Permissions
    {
        public const string Read = "purchasing.read";
        public const string Write = "purchasing.write";
        public const string Receive = "purchasing.receive";
        public const string Delete = "purchasing.delete";
        public const string Export = "purchasing.export";
    }

    public static class Records
    {
        public const string Order = "purchasing.order";
    }

    public static class Events
    {
        public const string OrderCreated = "purchasing.order.created";
        public const string OrderPlaced = "purchasing.order.placed";
        public const string OrderCancelled = "purchasing.order.cancelled";
        public const string GoodsReceived = "purchasing.goods.received";
    }

    public static class Settings
    {
        public const string NumberPrefix = "numberPrefix";
        public const string NumberDigits = "numberDigits";
        public const string CompanyName = "companyName";
        public const string CompanyAddress = "companyAddress";
        public const string DeliveryAddress = "deliveryAddress";
    }

    /// <summary>The events of other modules this module keeps its read models from.</summary>
    public static readonly string[] CatalogEvents =
    [
        "suppliers.supplier.created", "suppliers.supplier.updated", "suppliers.supplier.deleted", "suppliers.price.changed",
        "products.product.created", "products.product.updated", "products.product.deleted",
    ];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Bestellungen ansehen", "Bestellungen und Wareneingänge lesen und drucken.", PlatformRole.User)
            .Permission(Permissions.Write, "Bestellen", "Bestellungen anlegen, ändern, bestellen und stornieren.", PlatformRole.User)
            .Permission(Permissions.Receive, "Wareneingang buchen", "Gelieferte Mengen erfassen.", PlatformRole.User)
            .Permission(Permissions.Delete, "Bestellungen löschen", "Entwürfe löschen.")
            .Permission(Permissions.Export, "Bestellungen exportieren", "Die Liste als CSV herunterladen.", PlatformRole.User)

            .Event<PurchaseEventPayload>(Events.OrderCreated, 1, "Eine Bestellung wurde angelegt.")
            .Event<PurchaseEventPayload>(Events.OrderPlaced, 1, "Eine Bestellung wurde beim Lieferanten bestellt.")
            .Event<PurchaseEventPayload>(Events.OrderCancelled, 1, "Eine Bestellung wurde storniert.")
            .Event<GoodsReceivedPayload>(Events.GoodsReceived, 1, "Ware ist eingegangen (Artikel und Mengen einer Lieferung).")

            .Setting(new SettingDefinition(Settings.NumberPrefix, "Präfix der Bestellnummer", SettingType.Text)
            {
                Default = "B-", Max = 10, Pattern = "^[A-Za-z0-9-_/]*$", Group = "Nummern",
            })
            .Setting(new SettingDefinition(Settings.NumberDigits, "Stellen der laufenden Nummer", SettingType.Number)
            {
                Default = "5", Min = 3, Max = 10, Required = true, Group = "Nummern",
            })
            .Setting(new SettingDefinition(Settings.CompanyName, "Firmenname auf Bestellungen", SettingType.Text) { Max = 100, Group = "Belege" })
            .Setting(new SettingDefinition(Settings.CompanyAddress, "Absenderzeile auf Bestellungen", SettingType.Text) { Max = 200, Group = "Belege" })
            .Setting(new SettingDefinition(Settings.DeliveryAddress, "Lieferanschrift (Vorschlag)", SettingType.Text)
            {
                Max = 300, Group = "Belege", Hint = "Steht als Hinweis auf neuen Bestellungen, z. B. „Lieferung an: Lager Nord, Tor 3“.",
            })

            .Menu("Einkauf", 30,
                new MenuEntry("Bestellungen", "/purchasing", "receipt", Permissions.Read))

            .RecordPage("purchasing.order", "Bestellung", "receipt", "/purchasing/Details?id={id}")
            .CustomFields(Records.Order, "Bestellung")
            .Database<PurchasingDbContext>(PurchasingDbContext.SchemaName)
            .DashboardTile<PurchasingTile>()
            .Search<PurchasingSearch>();

        foreach (var type in CatalogEvents)
        {
            module.On<PurchasingCatalog>(type);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<PurchasingService>();
        services.AddScoped<IExportSource, PurchasingExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => PurchasingApi.Map(api);
}
