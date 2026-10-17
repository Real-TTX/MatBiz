using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Configuration;
using MatBiz.Web.Platform;
using MatBiz.Web.Services;
using MatPlatform;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Admin;

/// <summary>Monitoring for administrators: version, health checks, database, modules, the last warnings and errors, and the maintenance.</summary>
public sealed class SystemModel(
    SystemService system,
    MatBizPlatform platformApi,
    ModuleRegistry registry,
    RecentLogs logs,
    ConfigStore config,
    IServiceProvider services,
    IAuditLog audit) : PageModelBase
{
    public DatabaseInfo? Database { get; private set; }

    public string? DatabaseError { get; private set; }

    public IReadOnlyList<MatHealthCheck> Checks { get; private set; } = [];

    public IReadOnlyList<LogLine> Logs => logs.Lines;

    public IReadOnlyList<RegisteredModule> Modules => registry.Modules;

    public string Version => AppVersion.Current;

    public string ApiVersion => PlatformInfo.ApiVersionText;

    public string DataDir => config.DataDir;

    public string Runtime => System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Head("System", "Zustand, Version und Protokoll der Installation.", ("Administration", null), ("System", null));
        try
        {
            Database = await system.GetDatabaseAsync(ct);
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or InvalidOperationException)
        {
            DatabaseError = ex.Message;
        }

        Checks = await platformApi.CheckHealthAsync(new MatPlatformCall(HttpContext, "de", "admin"), ct);
    }

    public async Task<IActionResult> OnPostMaintainAsync(CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var result = await MaintenanceService.RunAsync(scope.ServiceProvider, ct);
        await audit.WriteAsync("maintenance", null, null, $"{result.Total} alte Einträge entfernt", ct);
        Flash($"Aufgeräumt: {result.Sessions} Sitzungen, {result.AuditEntries} Audit-Einträge, {result.ExpiredLinks} Links, {result.Deliveries} Zustellungen, {result.OutboxMessages} Ereignisse.");
        return RedirectToPage();
    }

    public static string Tone(string status) => status switch { "ok" => "ok", "degraded" => "warn", _ => "error" };

    public static string Text(string status) => status switch { "ok" => "in Ordnung", "degraded" => "eingeschränkt", _ => "ausgefallen" };
}
