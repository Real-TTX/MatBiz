using MatBiz.Modules.Suppliers.Api;
using MatBiz.Modules.Suppliers.Data;
using MatBiz.Modules.Suppliers.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Suppliers;

/// <summary>
/// Lieferanten: suppliers with address, terms of payment and our customer number there, and the purchase prices per article. The articles come from
/// the events of the module "products" (version 1): this module keeps a read model of them and never reads the schema of another module.
/// </summary>
public sealed class SuppliersModule : MatBizModule
{
    public const string ModuleId = "suppliers";

    public override string Id => ModuleId;

    public override string Name => "Lieferanten";

    public override string Description => "Lieferanten mit Zahlungsbedingungen und Einkaufspreisen je Artikel.";

    public override string Version => "1.0.0";

    public override string Icon => "building";

    public static class Permissions
    {
        public const string Read = "suppliers.read";
        public const string Write = "suppliers.write";
        public const string Delete = "suppliers.delete";
        public const string Export = "suppliers.export";
        public const string Prices = "suppliers.prices";
    }

    public static class Records
    {
        public const string Supplier = "suppliers.supplier";
    }

    public static class Events
    {
        public const string SupplierCreated = "suppliers.supplier.created";
        public const string SupplierUpdated = "suppliers.supplier.updated";
        public const string SupplierDeleted = "suppliers.supplier.deleted";
        public const string PriceChanged = "suppliers.price.changed";
    }

    public static class Settings
    {
        public const string NumberPrefix = "numberPrefix";
        public const string NumberDigits = "numberDigits";
        public const string DefaultCountry = "defaultCountry";
        public const string DefaultPaymentTermDays = "defaultPaymentTermDays";
    }

    /// <summary>The events of the module "products" this module listens to.</summary>
    public static readonly string[] ProductEvents = ["products.product.created", "products.product.updated", "products.product.deleted"];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Lieferanten ansehen", "Lieferanten und ihre Stammdaten lesen.", PlatformRole.User)
            .Permission(Permissions.Write, "Lieferanten bearbeiten", "Lieferanten anlegen und ändern.", PlatformRole.User)
            .Permission(Permissions.Delete, "Lieferanten löschen", "Lieferanten mit ihren Einkaufspreisen löschen.")
            .Permission(Permissions.Export, "Lieferanten exportieren", "Die Lieferantenliste als CSV herunterladen.", PlatformRole.User)
            .Permission(Permissions.Prices, "Einkaufskonditionen", "Die Einkaufspreise der Lieferanten sehen und pflegen (Seiten und API).")

            .Event<SupplierEventPayload>(Events.SupplierCreated, 1, "Ein Lieferant wurde angelegt.")
            .Event<SupplierEventPayload>(Events.SupplierUpdated, 1, "Ein Lieferant wurde geändert (auch gesperrt).")
            .Event<SupplierEventPayload>(Events.SupplierDeleted, 1, "Ein Lieferant wurde gelöscht.")
            .Event<PriceEventPayload>(Events.PriceChanged, 1, "Ein Einkaufspreis wurde angelegt, geändert oder entfernt.")

            .Setting(new SettingDefinition(Settings.NumberPrefix, "Präfix der Lieferantennummer", SettingType.Text)
            {
                Default = "L-", Max = 10, Pattern = "^[A-Za-z0-9-_/]*$", Group = "Lieferantennummern", Hint = "Steht vor der laufenden Nummer, z. B. L- für L-00042.",
            })
            .Setting(new SettingDefinition(Settings.NumberDigits, "Stellen der laufenden Nummer", SettingType.Number)
            {
                Default = "5", Min = 3, Max = 10, Required = true, Group = "Lieferantennummern",
            })
            .Setting(new SettingDefinition(Settings.DefaultCountry, "Land für neue Lieferanten", SettingType.Text)
            {
                Default = "DE", Max = 2, Pattern = "^[A-Z]{2}$", Group = "Vorschläge", Hint = "Ländercode mit zwei Buchstaben.",
            })
            .Setting(new SettingDefinition(Settings.DefaultPaymentTermDays, "Zahlungsziel für neue Lieferanten (Tage)", SettingType.Number)
            {
                Default = "30", Min = 0, Max = 365, Required = true, Group = "Vorschläge",
            })

            .Menu("Einkauf", 30,
                new MenuEntry("Lieferanten", "/suppliers", "building", Permissions.Read))

            .RecordPage("suppliers.supplier", "Lieferant", "building", "/suppliers/Details?id={id}")
            .CustomFields(Records.Supplier, "Lieferant")
            .Database<SuppliersDbContext>(SuppliersDbContext.SchemaName)
            .DashboardTile<SupplierTile>()
            .Search<SupplierSearch>()
            .Share<SupplierShare>();

        foreach (var type in ProductEvents)
        {
            module.On<ProductCatalog>(type);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<SupplierService>();
        services.AddScoped<IImportTarget, SupplierImport>();
        services.AddScoped<IExportSource, SupplierExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => SuppliersApi.Map(api);
}
