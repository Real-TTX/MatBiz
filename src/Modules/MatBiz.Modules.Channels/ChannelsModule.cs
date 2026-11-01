using MatBiz.Modules.Channels.Api;
using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Channels;

/// <summary>
/// Vertriebskanäle: an article is kept once, in MatBiz, and offered on Shopify, eBay, Kleinanzeigen, Audio-Markt and the HiFi-Forum. Shopify and eBay
/// are served through their APIs by background work; the channels without an API through the browser extension "MatBiz", which fills in their forms
/// from the API of this module. A sale on one channel (or an order in MatBiz) ends the offers of a single piece on all the others.
/// </summary>
public sealed class ChannelsModule : MatBizModule
{
    public const string ModuleId = "channels";

    public override string Id => ModuleId;

    public override string Name => "Vertriebskanäle";

    public override string Description => "Artikel auf Shopify, eBay, Kleinanzeigen, Audio-Markt und im HiFi-Forum anbieten, Bestand und Bestellungen abgleichen.";

    public override string Version => "1.0.0";

    public override string Icon => "share";

    public static class Permissions
    {
        public const string Read = "channels.read";
        public const string Write = "channels.write";
    }

    public static class Events
    {
        public const string ListingPublished = "channels.listing.published";
        public const string ListingEnded = "channels.listing.ended";
        public const string ListingSold = "channels.listing.sold";
        public const string OrderReceived = "channels.order.received";
    }

    public static class Settings
    {
        public const string AdFooter = "adFooter";
        public const string ShopifyDomain = "shopify.domain";
        public const string ShopifyToken = "shopify.token";
        public const string ShopifyLocation = "shopify.location";
        public const string EbayClientId = "ebay.clientId";
        public const string EbayClientSecret = "ebay.clientSecret";
        public const string EbayRefreshToken = "ebay.refreshToken";
        public const string EbayRuName = "ebay.ruName";
        public const string EbaySandbox = "ebay.sandbox";
        public const string EbayMarketplace = "ebay.marketplace";
        public const string EbayCategory = "ebay.category";
        public const string EbayLocation = "ebay.location";
        public const string EbayPaymentPolicy = "ebay.paymentPolicy";
        public const string EbayReturnPolicy = "ebay.returnPolicy";
        public const string EbayFulfillmentPolicy = "ebay.fulfillmentPolicy";

        public static string Enabled(ChannelKind channel) => Key(channel) + ".enabled";

        public static string Markup(ChannelKind channel) => Key(channel) + ".markup";

        public static string Key(ChannelKind channel) => channel switch
        {
            ChannelKind.Shopify => "shopify",
            ChannelKind.Ebay => "ebay",
            ChannelKind.Kleinanzeigen => "kleinanzeigen",
            ChannelKind.AudioMarkt => "audiomarkt",
            _ => "hififorum",
        };
    }

    /// <summary>The article events (read in again from the button "Artikel einlesen").</summary>
    public static readonly string[] ProductEvents = ["products.product.created", "products.product.updated", "products.product.deleted"];

    /// <summary>The events of other modules this module listens to.</summary>
    public static readonly string[] CatalogEvents =
        ["products.product.created", "products.product.updated", "products.product.deleted", "sales.order.confirmed", "stock.movement.booked"];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Kanäle ansehen", "Angebote auf den Kanälen und Bestellungen aus den Kanälen sehen.", PlatformRole.User)
            .Permission(Permissions.Write, "Auf Kanälen anbieten", "Artikel einstellen, ändern, beenden, als verkauft melden; die Browser-Erweiterung braucht dieses Recht.",
                PlatformRole.User)

            .Event<ListingEventPayload>(Events.ListingPublished, 1, "Ein Artikel ist auf einem Kanal online.")
            .Event<ListingEventPayload>(Events.ListingEnded, 1, "Ein Angebot auf einem Kanal ist beendet.")
            .Event<ListingEventPayload>(Events.ListingSold, 1, "Ein Artikel wurde über einen Kanal verkauft.")
            .Event<ChannelOrderPayload>(Events.OrderReceived, 1, "Eine Bestellung kam über einen Kanal herein (der Vertrieb legt daraus einen Auftrag an).")

            .Setting(new SettingDefinition(Settings.AdFooter, "Fußtext jeder Anzeige", SettingType.Textarea)
            {
                Max = 1000, Group = "Anzeigen", Hint = "Steht unter jeder Beschreibung, z. B. Abholung, Versand, Gewährleistung.",
            });

        foreach (var channel in Enum.GetValues<ChannelKind>())
        {
            var group = ChannelLabels.Of(channel);
            module.Setting(new SettingDefinition(Settings.Enabled(channel), $"{group} nutzen", SettingType.Bool) { Default = "false", Group = group });
            module.Setting(new SettingDefinition(Settings.Markup(channel), "Preisaufschlag in %", SettingType.Number)
            {
                Default = "0", Min = -50, Max = 100, Group = group, ShowIf = Settings.Enabled(channel),
                Hint = "Auf den Endpreis des Artikels, z. B. für die Gebühren des Kanals. Ein eigener Preis am Angebot geht vor.",
            });
        }

        module
            .Setting(new SettingDefinition(Settings.ShopifyDomain, "Shop-Adresse", SettingType.Text)
            {
                Max = 200, Group = "Shopify", ShowIf = Settings.Enabled(ChannelKind.Shopify), Pattern = "^[a-z0-9][a-z0-9-]*\\.myshopify\\.com$",
                Hint = "z. B. topas-hifi.myshopify.com",
            })
            .Setting(new SettingDefinition(Settings.ShopifyToken, "Admin-API-Zugriffstoken", SettingType.Secret)
            {
                Group = "Shopify", ShowIf = Settings.Enabled(ChannelKind.Shopify),
                Hint = "Aus einer eigenen App im Shopify-Admin (Rechte: Produkte, Inventar, Bestellungen lesen/schreiben). Beginnt mit shpat_.",
            })
            .Setting(new SettingDefinition(Settings.ShopifyLocation, "Lagerort-Id", SettingType.Text)
            {
                Max = 100, Group = "Shopify", ShowIf = Settings.Enabled(ChannelKind.Shopify),
                Hint = "Optional: gid://shopify/Location/… für den Bestand; leer: der erste Lagerort des Shops.",
            })
            .Setting(new SettingDefinition(Settings.EbayClientId, "App-ID (Client ID)", SettingType.Text)
            {
                Max = 200, Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay), Hint = "Aus dem eBay Developer Program (Application Keys).",
            })
            .Setting(new SettingDefinition(Settings.EbayClientSecret, "Cert-ID (Client Secret)", SettingType.Secret) { Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay) })
            .Setting(new SettingDefinition(Settings.EbayRuName, "RuName (eBay Redirect URL name)", SettingType.Text)
            {
                Max = 200, Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay),
                Hint = "Aus „User Tokens“ im eBay Developer Program; dort als Accept-URL die Adresse von Vertriebskanäle › eBay verbinden eintragen. Dann genügt der Knopf „Mit eBay verbinden“.",
            })
            .Setting(new SettingDefinition(Settings.EbayRefreshToken, "Refresh-Token (statt „Mit eBay verbinden“)", SettingType.Secret)
            {
                Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay),
                Hint = "Nur nötig ohne den Knopf „Mit eBay verbinden“: Scopes sell.inventory, sell.fulfillment, sell.account; gilt 18 Monate.",
            })
            .Setting(new SettingDefinition(Settings.EbaySandbox, "Sandbox (Test) statt echtem eBay", SettingType.Bool)
            {
                Default = "false", Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay),
            })
            .Setting(new SettingDefinition(Settings.EbayMarketplace, "Marktplatz", SettingType.Select)
            {
                Default = "EBAY_DE", Options = [new("EBAY_DE", "eBay.de"), new("EBAY_AT", "eBay.at")], Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay),
            })
            .Setting(new SettingDefinition(Settings.EbayCategory, "Kategorie-Id (Standard)", SettingType.Text)
            {
                Max = 20, Pattern = "^[0-9]*$", Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay),
                Hint = "Die eBay-Kategorie für Angebote ohne eigene, z. B. 14969 (Verstärker).",
            })
            .Setting(new SettingDefinition(Settings.EbayLocation, "Artikelstandort (merchantLocationKey)", SettingType.Text)
            {
                Max = 36, Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay),
            })
            .Setting(new SettingDefinition(Settings.EbayPaymentPolicy, "Zahlungsrichtlinie (Id)", SettingType.Text) { Max = 40, Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay) })
            .Setting(new SettingDefinition(Settings.EbayReturnPolicy, "Rücknahmerichtlinie (Id)", SettingType.Text) { Max = 40, Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay) })
            .Setting(new SettingDefinition(Settings.EbayFulfillmentPolicy, "Versandrichtlinie (Id)", SettingType.Text) { Max = 40, Group = "eBay", ShowIf = Settings.Enabled(ChannelKind.Ebay) })

            .Menu("Vertriebskanäle", 15,
                new MenuEntry("Artikel im Vertrieb", "/channels", "share", Permissions.Read),
                new MenuEntry("Bestellungen", "/channels/Orders", "receipt", Permissions.Read),
                new MenuEntry("Aus Shopify übernehmen", "/channels/Shopify", "download", Permissions.Write),
                new MenuEntry("eBay verbinden", "/channels/Ebay", "link", Permissions.Write))

            .RecordPage("channels.listing", "Angebot auf einem Kanal", "share", "/channels/Product?listing={id}")
            .Database<ChannelsDbContext>(ChannelsDbContext.SchemaName)
            .DashboardTile<ChannelsTile>();

        foreach (var type in CatalogEvents)
        {
            module.On<ChannelCatalog>(type);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<ChannelService>();
        services.AddScoped<ChannelOrders>();
        services.AddHttpClient(ShopifyAdapter.ClientName, c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient(EbayAdapter.ClientName, c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddSingleton<EbayTokens>();
        services.AddScoped<EbayConnect>();
        services.AddScoped<ShopifyAdapter>();
        services.AddScoped<IChannelAdapter>(sp => sp.GetRequiredService<ShopifyAdapter>());
        services.AddScoped<ShopifyImport>();
        services.AddScoped<MatCmsExport>();
        services.AddScoped<IProductChannels, ProductChannelsSource>();
        services.AddScoped<IChannelAdapter, EbayAdapter>();
        services.AddHostedService<ChannelWorker>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => ChannelsApi.Map(api);
}
