using System.Text.Json;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Configuration;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Services;
using MatPlatform;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Platform;

/// <summary>
/// MatBiz as an app of the platform contract of the Mat family (MatDesign docs/PLATFORM.md), on the shared package MatPlatform (the folder <c>MatPlatform/</c>,
/// a copy): how Mattiverse shows it (<see cref="Describe"/>), its values, the few settings and its health. The health is also the Docker health check.
/// This is the contract of the <b>family</b> at <c>/api</c>; the REST API of MatBiz itself is <c>/api/v1</c>.
/// </summary>
public sealed class MatBizPlatform(
    IDbContextFactory<PlatformDbContext> factory,
    ConfigStore config,
    ModuleRegistry registry,
    IServiceProvider services,
    IAuditLog audit,
    TimeProvider clock) : IMatPlatformState, IMatPlatformConfiguration, IMatPlatformActions, IMatPlatformHealth
{
    /// <summary>The id of MatBiz in the platform (and the default client id in MatIdentity).</summary>
    public const string AppId = "matbiz";

    public const string Accent = "#17b0a7";

    public static void Describe(MatPlatformBuilder o)
    {
        var T = o.T;
        o.App(AppId, "MatBiz", T("Modulares ERP", "Modular ERP"), AppVersion.Current, "/favicon.svg", Accent);

        o.Page("overview", T("Übersicht", "Overview"), "dashboard",
            MatSection.Tiles("tenants", "users", "modules", "plugins", "lastBackup", "pendingEvents", "failedWebhooks"),
            MatSection.Actions("openAdmin", "runMaintenance"));
        o.Page("settings", T("Einstellungen", "Settings"), "settings",
            MatSection.Form(T("Server", "Server"), "publicUrl", "timeZone"),
            MatSection.Form(T("Sicherheit", "Security"), "sessionDays", "requireTotpForAdmins", "allowAssemblyPlugins"));

        o.Tile("tenants", T("Mandanten", "Tenants"), icon: "briefcase");
        o.Tile("users", T("Aktive Benutzer", "Active users"), icon: "users");
        o.Tile("modules", T("Module", "Modules"), icon: "layers");
        o.Tile("plugins", T("Aktive Plugins", "Active plugins"), icon: "plug");
        o.Tile("lastBackup", T("Letzte Sicherung", "Last backup"), "time", icon: "archive");
        o.Tile(new MatStateItem("pendingEvents", T("Wartende Ereignisse", "Pending events")) { Icon = "activity", WarnAbove = 100 });
        o.Tile(new MatStateItem("failedWebhooks", T("Fehlgeschlagene Webhooks", "Failed webhooks")) { Icon = "alert", WarnAbove = 0 });

        o.Field(new MatField("publicUrl", T("Öffentliche Adresse", "Public address"), "url")
        {
            Hint = T("Für Freigabelinks, z. B. https://erp.example.de. Leer: aus der Anfrage.", "For share links. Empty: taken from the request."),
        });
        o.Field(new MatField("timeZone", T("Zeitzone", "Time zone"), "text") { Required = true, Placeholder = "Europe/Berlin", Restart = true });
        o.Field(new MatField("sessionDays", T("Sitzungsdauer in Tagen", "Session length (days)"), "number") { Required = true, Min = 1, Max = 365 });
        o.Field(new MatField("requireTotpForAdmins", T("Zweiter Faktor für Administratoren", "Second factor for administrators"), "bool"));
        o.Field(new MatField("allowAssemblyPlugins", T("Assembly-Plugins erlauben", "Allow assembly plugins"), "bool")
        {
            Hint = T("Aus: nur Integrations-Plugins (außerhalb des Prozesses).", "Off: integration plugins only (out of process)."),
        });

        o.LinkAction("openAdmin", T("Administration öffnen", "Open admin"), "external", "/Admin/System");
        o.PostAction("runMaintenance", T("Aufräumen (Sitzungen, Protokolle)", "Clean up (sessions, logs)"), "broom");

        o.Role("admin", "Administrator");
        o.Role("user", T("Benutzer", "User"));
    }

    public async Task<IReadOnlyDictionary<string, MatStateValue>> GetStateAsync(MatPlatformCall call, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var lastBackup = await db.BackupRun.Where(r => r.Status == BackupRunStatus.Success).MaxAsync(r => (DateTime?)r.EndDate, ct);
        var pending = await PendingEventsAsync(db, ct);
        var failed = await db.WebhookDelivery.CountAsync(d => d.State == DeliveryState.Failed, ct);
        return new Dictionary<string, MatStateValue>
        {
            ["tenants"] = new(await db.Tenant.CountAsync(t => t.IsActive, ct)),
            ["users"] = new(await db.User.CountAsync(u => u.IsActive, ct)),
            ["modules"] = new(registry.Modules.Count(m => !m.IsCore)),
            ["plugins"] = new(await db.Plugin.CountAsync(p => p.State == PluginState.Enabled, ct)),
            ["lastBackup"] = new(lastBackup is { } last ? new DateTimeOffset(DateTime.SpecifyKind(last, DateTimeKind.Utc)) : null),
            ["pendingEvents"] = new(pending, pending > 100 ? "warn" : null),
            ["failedWebhooks"] = new(failed, failed > 0 ? "warn" : null),
        };
    }

    public Task<IReadOnlyDictionary<string, object?>> GetConfigurationAsync(MatPlatformCall call, CancellationToken ct)
    {
        var c = config.Current;
        return Task.FromResult<IReadOnlyDictionary<string, object?>>(new Dictionary<string, object?>
        {
            ["publicUrl"] = c.Server.PublicUrl,
            ["timeZone"] = c.Server.TimeZone,
            ["sessionDays"] = c.Security.SessionDays,
            ["requireTotpForAdmins"] = c.Security.RequireTotpForAdmins,
            ["allowAssemblyPlugins"] = c.Plugins.AllowAssemblyPlugins,
        });
    }

    public async Task<IReadOnlyDictionary<string, string>> ConfigureAsync(IReadOnlyDictionary<string, JsonElement> values, MatPlatformCall call, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>();
        if (values.TryGetValue("timeZone", out var zone) && zone.ValueKind == JsonValueKind.String && !TimeZoneInfo.TryFindSystemTimeZoneById(zone.GetString()!, out _))
        {
            errors["timeZone"] = call.T("Diese Zeitzone ist unbekannt.", "Unknown time zone.");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        // MatPlatform has checked types, limits and required fields against the definition.
        config.Update(c =>
        {
            foreach (var (key, value) in values)
            {
                switch (key)
                {
                    case "publicUrl": c.Server.PublicUrl = (value.GetString() ?? string.Empty).TrimEnd('/'); break;
                    case "timeZone": c.Server.TimeZone = value.GetString() ?? c.Server.TimeZone; break;
                    case "sessionDays": c.Security.SessionDays = value.GetInt32(); break;
                    case "requireTotpForAdmins": c.Security.RequireTotpForAdmins = value.GetBoolean(); break;
                    case "allowAssemblyPlugins": c.Plugins.AllowAssemblyPlugins = value.GetBoolean(); break;
                }
            }
        });
        await audit.WriteAsync("settings.changed", "AppConfig", null, $"über die Plattform-API ({call.Caller}): {string.Join(", ", values.Keys)}", ct);
        return errors;
    }

    public async Task<MatActionResult?> RunActionAsync(string id, MatPlatformCall call, CancellationToken ct)
    {
        if (id != "runMaintenance")
        {
            return null;
        }

        using var scope = services.CreateScope();
        var result = await MaintenanceService.RunAsync(scope.ServiceProvider, ct);
        return new MatActionResult(true, call.T($"{result.Total} alte Einträge entfernt.", $"{result.Total} old entries removed."));
    }

    public async Task<IReadOnlyList<MatHealthCheck>> CheckHealthAsync(MatPlatformCall call, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Database.CanConnectAsync(ct))
        {
            return [new MatHealthCheck("database", "down", call.T("Die Datenbank ist nicht erreichbar.", "The database cannot be reached."))];
        }

        var checks = new List<MatHealthCheck> { new("database", "ok") };
        var now = clock.GetUtcNow().UtcDateTime;

        // Backups: a plan that is on should have succeeded within a week.
        if (await db.BackupPlan.AnyAsync(p => p.IsEnabled, ct))
        {
            var last = await db.BackupRun.Where(r => r.Status == BackupRunStatus.Success).MaxAsync(r => (DateTime?)r.EndDate, ct);
            checks.Add(last is { } l && now - l < TimeSpan.FromDays(7)
                ? new MatHealthCheck("backup", "ok")
                : new MatHealthCheck("backup", "degraded", call.T("Seit über einer Woche keine erfolgreiche Sicherung.", "No successful backup for over a week.")));
        }

        // Events: something waiting for longer than a quarter of an hour means a handler or the dispatcher is stuck.
        var stuck = await db.OutboxMessage.CountAsync(m => m.ProcessedDate == null && m.OccurredDate < now.AddMinutes(-15), ct);
        checks.Add(stuck == 0 ? new MatHealthCheck("events", "ok")
            : new MatHealthCheck("events", "degraded", call.T($"{stuck} Ereignisse warten seit über 15 Minuten.", $"{stuck} events waiting for over 15 minutes.")));

        checks.Add(registry.Failures.Count == 0 ? new MatHealthCheck("plugins", "ok")
            : new MatHealthCheck("plugins", "degraded", call.T($"{registry.Failures.Count} Plugin(s) nicht geladen.", $"{registry.Failures.Count} plugin(s) not loaded.")));

        try
        {
            var drive = new DriveInfo(Path.GetFullPath(config.DataDir));
            checks.Add(drive.AvailableFreeSpace > 1L << 30 ? new MatHealthCheck("storage", "ok")
                : new MatHealthCheck("storage", "degraded", call.T("Weniger als 1 GB frei im Datenvolume.", "Less than 1 GB free in the data volume.")));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            checks.Add(new MatHealthCheck("storage", "degraded", ex.Message));
        }

        return checks;
    }

    private async Task<int> PendingEventsAsync(PlatformDbContext db, CancellationToken ct)
    {
        var count = await db.OutboxMessage.CountAsync(m => m.ProcessedDate == null, ct);
        using var scope = services.CreateScope();
        foreach (var database in registry.Databases)
        {
            var context = (Sdk.Data.ModuleDbContext)scope.ServiceProvider.GetRequiredService(database.ContextType);
            count += await context.OutboxMessage.CountAsync(m => m.ProcessedDate == null, ct);
        }

        return count;
    }
}
