using MatBiz.Modules.Transfer.Api;
using MatBiz.Modules.Transfer.Data;
using MatBiz.Modules.Transfer.Services;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Transfer;

/// <summary>
/// Import &amp; Export: CSV files into the records of all modules and out of them. The modules offer what can be imported (<c>IImportTarget</c>) and
/// exported (<c>IExportSource</c>); an import goes through the module's own rules, with a test run first and a list of the rows that did not fit.
/// </summary>
public sealed class TransferModule : MatBizModule
{
    public const string ModuleId = "transfer";

    public override string Id => ModuleId;

    public override string Name => "Import & Export";

    public override string Description => "CSV-Dateien in die Module importieren und aus ihnen exportieren.";

    public override string Version => "1.0.0";

    public override string Icon => "table";

    public static class Permissions
    {
        public const string Import = "transfer.import";
        public const string Export = "transfer.export";
    }

    public static class Events
    {
        public const string ImportCompleted = "transfer.import.completed";
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Import, "Importieren", "CSV-Dateien importieren (zusätzlich ist das Schreibrecht des Ziels nötig).")
            .Permission(Permissions.Export, "Exportieren", "Daten als CSV exportieren (zusätzlich ist das Exportrecht der Quelle nötig).", PlatformRole.User)

            .Event<ImportEventPayload>(Events.ImportCompleted, 1, "Ein Import wurde abgeschlossen.")

            .Menu("Daten", 80,
                new MenuEntry("Import & Export", "/transfer", "table", Permissions.Export))

            .Database<TransferDbContext>(TransferDbContext.SchemaName);
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddSingleton(new TransferStore(Path.Combine(context.DataDirectory, "uploads")));
        services.AddScoped<TransferService>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => TransferApi.Map(api);
}
