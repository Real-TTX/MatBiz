using MatBiz.Modules.Products.Api;
using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Products;

/// <summary>
/// Artikel &amp; Produkte: goods and services with sales and purchase prices, VAT rates, units and categories. Later modules (sales, purchasing,
/// stock, invoices) refer to articles by id and number and learn about changes through the events of this module.
/// </summary>
public sealed class ProductsModule : MatBizModule
{
    public const string ModuleId = "products";

    public override string Id => ModuleId;

    public override string Name => "Artikel & Produkte";

    public override string Description => "Waren und Dienstleistungen mit Preisen, Steuersätzen, Einheiten und Kategorien.";

    public override string Version => "1.0.0";

    public override string Icon => "box";

    public static class Permissions
    {
        public const string Read = "products.read";
        public const string Write = "products.write";
        public const string Delete = "products.delete";
        public const string Export = "products.export";
        public const string PurchasePrices = "products.purchase-prices";
    }

    public static class Records
    {
        public const string Product = "products.product";
    }

    public static class Lists
    {
        public const string Unit = "products.unit";
        public const string Condition = "products.condition";
    }

    public static class Events
    {
        public const string ProductCreated = "products.product.created";
        public const string ProductUpdated = "products.product.updated";
        public const string ProductDeleted = "products.product.deleted";
    }

    public static class Settings
    {
        public const string NumberPrefix = "numberPrefix";
        public const string NumberDigits = "numberDigits";
        public const string DefaultVatRate = "defaultVatRate";
        public const string Currency = "currency";
        public const string Units = "units";
        public const string UsePurchasePrices = "usePurchasePrices";
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Artikel ansehen", "Artikel, Preise und Kategorien lesen.", PlatformRole.User)
            .Permission(Permissions.Write, "Artikel bearbeiten", "Artikel und Kategorien anlegen und ändern.", PlatformRole.User)
            .Permission(Permissions.Delete, "Artikel löschen", "Artikel und Kategorien löschen.")
            .Permission(Permissions.Export, "Artikel exportieren", "Die Artikelliste als CSV herunterladen.", PlatformRole.User)
            .Permission(Permissions.PurchasePrices, "Einkaufspreise sehen", "Einkaufspreis und Marge sehen und ändern (Seiten, API, Export).")

            .Event<ProductEventPayload>(Events.ProductCreated, 1, "Ein Artikel wurde angelegt.")
            .Event<ProductEventPayload>(Events.ProductUpdated, 1, "Ein Artikel wurde geändert (auch Preis oder Status).")
            .Event<ProductEventPayload>(Events.ProductDeleted, 1, "Ein Artikel wurde gelöscht.")

            .Setting(new SettingDefinition(Settings.NumberPrefix, "Präfix der Artikelnummer", SettingType.Text)
            {
                Default = "A-", Max = 10, Pattern = "^[A-Za-z0-9-_/]*$", Group = "Artikelnummern", Hint = "Steht vor der laufenden Nummer, z. B. A- für A-00042.",
            })
            .Setting(new SettingDefinition(Settings.NumberDigits, "Stellen der laufenden Nummer", SettingType.Number)
            {
                Default = "5", Min = 3, Max = 10, Required = true, Group = "Artikelnummern",
            })
            .Setting(new SettingDefinition(Settings.DefaultVatRate, "Steuersatz für neue Artikel", SettingType.Select)
            {
                Default = "19", Options = [new("19", "19 % (regulär)"), new("7", "7 % (ermäßigt)"), new("0", "0 % (steuerfrei)")], Group = "Preise",
            })
            .Setting(new SettingDefinition(Settings.Currency, "Währung", SettingType.Select)
            {
                Default = "EUR", Options = [new("EUR", "Euro"), new("CHF", "Schweizer Franken")], Group = "Preise", Scope = SettingScope.Global,
            })
            .Setting(new SettingDefinition(Settings.UsePurchasePrices, "Einkaufspreise und Marge verwalten", SettingType.Bool)
            {
                Default = "true", Group = "Preise",
            })
            .Setting(new SettingDefinition(Settings.Units, "Einheiten", SettingType.Text)
            {
                Max = 300, Group = "Artikel",
                Hint = "Veraltet: Einheiten pflegst du jetzt unter Administration › Wertelisten › Einheiten; hier eingetragene gelten zusätzlich.",
            })

            .Menu("Artikel & Lager", 20,
                new MenuEntry("Artikel", "/products", "box", Permissions.Read),
                new MenuEntry("Kategorien", "/products/Categories", "tag", Permissions.Read))

            .RecordPage("products.product", "Artikel", "box", "/products/Details?id={id}")
            .Database<ProductsDbContext>(ProductsDbContext.SchemaName)
            .DashboardTile<ProductTile>()
            .CustomFields(Records.Product, "Artikel")
            .Lookup(Lists.Unit, "Einheiten", ("stueck", "Stück"), ("stunde", "Stunde"), ("tag", "Tag"), ("kg", "kg"), ("m", "m"), ("m2", "m²"), ("liter", "Liter"),
                ("paket", "Paket"))
            .Lookup(Lists.Condition, "Zustand", ("neu", "Neu"), ("vorfuehr", "Vorführgerät"), ("b-ware", "B-Ware"), ("gebraucht", "Gebraucht"),
                ("defekt", "Defekt / für Bastler"))
            .Search<ProductSearch>()
            .Share<ProductShare>();
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddSingleton(new ImageStore(Path.Combine(context.DataDirectory, "images")));
        services.AddScoped<ProductService>();
        services.AddScoped<VariantService>();
        services.AddScoped<PricingService>();
        services.AddScoped<RelationService>();
        services.AddSingleton(new AttachmentStore(Path.Combine(context.DataDirectory, "files")));
        services.AddScoped<AttachmentService>();
        services.AddScoped<IImportTarget, ProductImport>();
        services.AddScoped<IExportSource, ProductExport>();
        services.AddScoped<IProductImages, ProductImageSource>();
        services.AddScoped<IProductCatalog, ProductCatalogSource>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => ProductsApi.Map(api);
}
