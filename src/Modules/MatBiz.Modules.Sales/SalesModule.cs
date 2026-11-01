using MatBiz.Modules.Sales.Api;
using MatBiz.Modules.Sales.Data;
using MatBiz.Modules.Sales.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Sales;

/// <summary>
/// Vertrieb &amp; Aufträge: quotes and orders for the customers of the CRM with the articles of the module "products" (both known from their events,
/// in read models of this module), lines with discount and VAT, totals per VAT rate, the way from a quote to an order, a print view. Invoices,
/// stock and delivery notes follow in their own modules and learn about orders from the events of this one.
/// </summary>
public sealed class SalesModule : MatBizModule
{
    public const string ModuleId = "sales";

    public override string Id => ModuleId;

    public override string Name => "Vertrieb & Aufträge";

    public override string Description => "Angebote und Aufträge mit Positionen, Rabatten und Mehrwertsteuer.";

    public override string Version => "1.0.0";

    public override string Icon => "receipt";

    public static class Permissions
    {
        public const string Read = "sales.read";
        public const string Write = "sales.write";
        public const string Delete = "sales.delete";
        public const string Export = "sales.export";
    }

    public static class Records
    {
        /// <summary>Offers and orders share their custom fields.</summary>
        public const string Document = "sales.document";
    }

    public static class Events
    {
        public const string QuoteCreated = "sales.quote.created";
        public const string QuoteSent = "sales.quote.sent";
        public const string QuoteAccepted = "sales.quote.accepted";
        public const string QuoteRejected = "sales.quote.rejected";
        public const string OrderCreated = "sales.order.created";
        public const string OrderConfirmed = "sales.order.confirmed";
        public const string OrderCompleted = "sales.order.completed";
        public const string OrderCancelled = "sales.order.cancelled";
    }

    public static class Settings
    {
        public const string QuotePrefix = "quotePrefix";
        public const string OrderPrefix = "orderPrefix";
        public const string NumberDigits = "numberDigits";
        public const string QuoteValidDays = "quoteValidDays";
        public const string Terms = "terms";
        public const string CompanyName = "companyName";
        public const string CompanyAddress = "companyAddress";
        public const string ChannelCustomer = "channelCustomer";
    }

    /// <summary>The events of other modules this module keeps its read models from.</summary>
    public static readonly string[] CatalogEvents =
        ["crm.customer.created", "crm.customer.updated", "crm.customer.deleted", "products.product.created", "products.product.updated", "products.product.deleted"];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Angebote und Aufträge ansehen", "Angebote und Aufträge lesen und drucken.", PlatformRole.User)
            .Permission(Permissions.Write, "Angebote und Aufträge bearbeiten", "Anlegen, Positionen ändern, versenden, bestätigen, abschließen.", PlatformRole.User)
            .Permission(Permissions.Delete, "Angebote und Aufträge löschen", "Entwürfe und offene Aufträge löschen.")
            .Permission(Permissions.Export, "Angebote und Aufträge exportieren", "Die Liste als CSV herunterladen.", PlatformRole.User)

            .Event<SalesEventPayload>(Events.QuoteCreated, 1, "Ein Angebot wurde angelegt.")
            .Event<SalesEventPayload>(Events.QuoteSent, 1, "Ein Angebot wurde versendet.")
            .Event<SalesEventPayload>(Events.QuoteAccepted, 1, "Ein Angebot wurde angenommen.")
            .Event<SalesEventPayload>(Events.QuoteRejected, 1, "Ein Angebot wurde abgelehnt.")
            .Event<SalesEventPayload>(Events.OrderCreated, 1, "Ein Auftrag wurde angelegt (auch aus einem Angebot).")
            .Event<SalesEventPayload>(Events.OrderConfirmed, 1, "Ein Auftrag wurde bestätigt.")
            .Event<SalesEventPayload>(Events.OrderCompleted, 1, "Ein Auftrag wurde abgeschlossen.")
            .Event<SalesEventPayload>(Events.OrderCancelled, 1, "Ein Auftrag wurde storniert.")

            .Setting(new SettingDefinition(Settings.QuotePrefix, "Präfix der Angebotsnummer", SettingType.Text)
            {
                Default = "AN-", Max = 10, Pattern = "^[A-Za-z0-9-_/]*$", Group = "Nummern",
            })
            .Setting(new SettingDefinition(Settings.OrderPrefix, "Präfix der Auftragsnummer", SettingType.Text)
            {
                Default = "AU-", Max = 10, Pattern = "^[A-Za-z0-9-_/]*$", Group = "Nummern",
            })
            .Setting(new SettingDefinition(Settings.NumberDigits, "Stellen der laufenden Nummer", SettingType.Number)
            {
                Default = "5", Min = 3, Max = 10, Required = true, Group = "Nummern",
            })
            .Setting(new SettingDefinition(Settings.QuoteValidDays, "Angebote gültig (Tage)", SettingType.Number)
            {
                Default = "30", Min = 1, Max = 365, Required = true, Group = "Vorschläge",
            })
            .Setting(new SettingDefinition(Settings.Terms, "Zahlungsbedingungen", SettingType.Text)
            {
                Default = "Zahlbar innerhalb von 14 Tagen ohne Abzug.", Max = 300, Group = "Vorschläge",
            })
            .Setting(new SettingDefinition(Settings.CompanyName, "Firmenname auf Belegen", SettingType.Text) { Max = 100, Group = "Belege" })
            .Setting(new SettingDefinition(Settings.CompanyAddress, "Absenderzeile auf Belegen", SettingType.Text)
            {
                Max = 200, Group = "Belege", Hint = "z. B. Hafenstraße 1 · 24103 Kiel",
            })

            .Setting(new SettingDefinition(Settings.ChannelCustomer, "Kunde für Bestellungen aus Kanälen", SettingType.Text)
            {
                Max = 40, Group = "Vertriebskanäle",
                Hint = "Die Kundennummer (z. B. K-00001 „Online-Kunden“), auf die Bestellungen aus Shopify, eBay und Kleinanzeigen als Auftrag gebucht werden; der Käufer steht in der Lieferadresse.",
            })

            .Menu("Vertrieb & Kunden", 10,
                new MenuEntry("Angebote", "/sales?art=Quote", "file-text", Permissions.Read),
                new MenuEntry("Aufträge", "/sales?art=Order", "receipt", Permissions.Read))

            .RecordPage("sales.quote", "Angebot", "file-text", "/sales/Details?id={id}")
            .RecordPage("sales.order", "Auftrag", "receipt", "/sales/Details?id={id}")
            .CustomFields(Records.Document, "Angebot / Auftrag")
            .Database<SalesDbContext>(SalesDbContext.SchemaName)
            .DashboardTile<SalesTile>()
            .Search<SalesSearch>();

        foreach (var type in CatalogEvents)
        {
            module.On<SalesCatalog>(type);
        }

        // Orders from the sales channels become confirmed orders (when the module "channels" is on).
        module.On<SalesChannelOrders>("channels.order.received");
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<SalesService>();
        services.AddScoped<IExportSource, SalesExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => SalesApi.Map(api);
}
