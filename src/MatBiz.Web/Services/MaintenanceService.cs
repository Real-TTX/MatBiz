using MatBiz.Sdk.Data;
using MatBiz.Web.Configuration;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Services;

/// <summary>What was cleaned up: how many rows of each kind were removed.</summary>
public sealed record MaintenanceResult(int Sessions, int AuditEntries, int BackupRuns, int ExpiredLinks, int Deliveries, int OutboxMessages)
{
    public int Total => Sessions + AuditEntries + BackupRuns + ExpiredLinks + Deliveries + OutboxMessages;
}

/// <summary>
/// Keeps the tables that only grow small: sessions and share links that ended long ago, delivered webhooks and events after two weeks, the audit log after
/// the configured time. Runs once a day (and on request on the system page). It deletes with single statements and never touches business data.
/// </summary>
public sealed class MaintenanceService(IServiceScopeFactory scopes, ILogger<MaintenanceService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var result = await RunAsync(scope.ServiceProvider, stoppingToken);
                    if (result.Total > 0)
                    {
                        logger.LogInformation("Maintenance removed {Total} old rows.", result.Total);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The maintenance run failed.");
                }

                await Task.Delay(Interval, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the application is stopping
        }
    }

    public static async Task<MaintenanceResult> RunAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<PlatformDbContext>();
        var clock = services.GetRequiredService<TimeProvider>();
        var config = services.GetRequiredService<ConfigStore>();
        var registry = services.GetRequiredService<ModuleRegistry>();
        var now = clock.GetUtcNow().UtcDateTime;
        var month = now.AddDays(-30);
        var twoWeeks = now.AddDays(-14);
        var year = now.AddDays(-365);

        var sessions = await db.UserSession.Where(s => s.ExpiresDate < month || (s.RevokedDate != null && s.RevokedDate < month)).ExecuteDeleteAsync(ct);
        var auditDays = config.Current.Security.AuditRetentionDays;
        var audit = auditDays > 0 ? await db.AuditLog.Where(a => a.OccurredDate < now.AddDays(-auditDays)).ExecuteDeleteAsync(ct) : 0;
        var runs = await db.BackupRun.Where(r => r.EndDate < year).ExecuteDeleteAsync(ct);
        var links = await db.ShareLink.IgnoreQueryFilters().Where(l => l.ExpiresDate < month || (l.RevokedDate != null && l.RevokedDate < month)).ExecuteDeleteAsync(ct);
        var deliveries = await db.WebhookDelivery.Where(d => d.State != DeliveryState.Pending && d.UpdateDate < twoWeeks).ExecuteDeleteAsync(ct);

        var outbox = await db.OutboxMessage.Where(m => m.ProcessedDate != null && m.ProcessedDate < twoWeeks).ExecuteDeleteAsync(ct);
        foreach (var database in registry.Databases)
        {
            var context = (ModuleDbContext)services.GetRequiredService(database.ContextType);
            outbox += await context.OutboxMessage.Where(m => m.ProcessedDate != null && m.ProcessedDate < twoWeeks).ExecuteDeleteAsync(ct);
        }

        return new MaintenanceResult(sessions, audit, runs, links, deliveries, outbox);
    }
}
