using MatBiz.Modules.Reporting.Api;
using MatBiz.Modules.Reporting.Data;
using MatBiz.Modules.Reporting.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Reporting;

/// <summary>
/// Reporting &amp; Business Intelligence: key figures and charts of revenue, order intake and payments by month and by customer. The numbers come
/// from the events of sales and invoicing into a fact table of this module (each event once; what happened before is read on demand), so the
/// reports never read the data of another module and never slow it down.
/// </summary>
public sealed class ReportingModule : MatBizModule
{
    public const string ModuleId = "reporting";

    public override string Id => ModuleId;

    public override string Name => "Reporting";

    public override string Description => "Kennzahlen und Diagramme zu Umsatz, Auftragseingang und Zahlungen.";

    public override string Version => "1.0.0";

    public override string Icon => "dashboard";

    public static class Permissions
    {
        public const string Read = "reporting.read";
        public const string Export = "reporting.export";
    }

    public static readonly string[] SourceEvents = ["invoicing.invoice.issued", "invoicing.payment.received", "sales.order.confirmed"];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Auswertungen ansehen", "Kennzahlen, Diagramme und Ranglisten sehen.")
            .Permission(Permissions.Export, "Kennzahlen exportieren", "Die Kennzahlen als CSV herunterladen.")

            .Menu("Finanzen", 50,
                new MenuEntry("Kennzahlen", "/reporting", "dashboard", Permissions.Read))

            .Database<ReportingDbContext>(ReportingDbContext.SchemaName)
            .DashboardTile<RevenueTile>();

        foreach (var type in SourceEvents)
        {
            module.On<FactCollector>(type);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<ReportingService>();
        services.AddScoped<IExportSource, FactExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => ReportingApi.Map(api);
}
