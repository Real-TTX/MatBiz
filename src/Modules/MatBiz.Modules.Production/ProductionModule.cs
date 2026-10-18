using MatBiz.Modules.Production.Api;
using MatBiz.Modules.Production.Data;
using MatBiz.Modules.Production.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Production;

/// <summary>
/// Produktion: bills of materials (which components make one unit of an article) and production orders (make a quantity; the components are
/// copied from the bill). A completed order is published with the components used, and the stock books them out and the article in. The articles
/// come from the events of "products".
/// </summary>
public sealed class ProductionModule : MatBizModule
{
    public const string ModuleId = "production";

    public override string Id => ModuleId;

    public override string Name => "Produktion";

    public override string Description => "Stücklisten und Fertigungsaufträge; das Lager bucht Komponenten ab und das Fertigprodukt zu.";

    public override string Version => "1.0.0";

    public override string Icon => "layers";

    public static class Permissions
    {
        public const string Read = "production.read";
        public const string Write = "production.write";
        public const string Boms = "production.boms";
    }

    public static class Events
    {
        public const string OrderCreated = "production.order.created";
        public const string OrderCompleted = "production.order.completed";
        public const string OrderCancelled = "production.order.cancelled";
    }

    /// <summary>The events of other modules this module keeps its read model from.</summary>
    public static readonly string[] CatalogEvents = ["products.product.created", "products.product.updated", "products.product.deleted"];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Fertigung ansehen", "Stücklisten und Fertigungsaufträge sehen.", PlatformRole.User)
            .Permission(Permissions.Write, "Fertigungsaufträge bearbeiten", "Aufträge anlegen, starten, abschließen und stornieren.", PlatformRole.User)
            .Permission(Permissions.Boms, "Stücklisten pflegen", "Stücklisten anlegen und ändern.")

            .Event<OrderEventPayload>(Events.OrderCreated, 1, "Ein Fertigungsauftrag wurde angelegt.")
            .Event<OrderEventPayload>(Events.OrderCompleted, 1, "Ein Fertigungsauftrag ist abgeschlossen (mit den verbrauchten Komponenten).")
            .Event<OrderEventPayload>(Events.OrderCancelled, 1, "Ein Fertigungsauftrag wurde storniert.")

            .Menu("Artikel & Lager", 20,
                new MenuEntry("Fertigungsaufträge", "/production", "layers", Permissions.Read),
                new MenuEntry("Stücklisten", "/production/Boms", "list", Permissions.Read))

            .RecordPage("production.order", "Fertigungsauftrag", "layers", "/production/Details?id={id}")
            .Database<ProductionDbContext>(ProductionDbContext.SchemaName)
            .DashboardTile<ProductionTile>()
            .Search<ProductionSearch>();

        foreach (var type in CatalogEvents)
        {
            module.On<ProductCatalog>(type);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<ProductionService>();
        services.AddScoped<IExportSource, OrderExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => ProductionApi.Map(api);
}
