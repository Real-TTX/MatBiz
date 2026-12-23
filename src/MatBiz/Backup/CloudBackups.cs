using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Todos;
using MatBiz.Host.Data;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Backup;

/// <summary>How the backups to MatCloud stand.</summary>
/// <param name="PlanId">The plan that shows: the one that failed, else the one that is on; null without a plan.</param>
/// <param name="PlanName">Its name.</param>
/// <param name="NextRunAt">When it runs next (UTC); null while it is off.</param>
/// <param name="LastOkAt">When a backup to the account that is connected now succeeded last (UTC).</param>
/// <param name="LastOkSize">The size of that backup.</param>
/// <param name="FailedAt">When the newest run of a plan failed (UTC); null while every plan's newest run succeeded.</param>
/// <param name="Failure">Why, in words (MatCloud's own when it refused).</param>
internal sealed record CloudBackupState(
    Guid? PlanId, string? PlanName, DateTime? NextRunAt, DateTime? LastOkAt, long LastOkSize, DateTime? FailedAt, string? Failure);

/// <summary>
/// The backups to MatCloud at a glance (C-05), from the plans and runs in the database: for the card and the page of the connection, the page of the
/// backups and "Zu erledigen". Asks nobody outside. A failure stands until a run of the same plan succeeds.
/// </summary>
internal sealed class CloudBackups(HostDbContext db, IBizHost host, ICloudAccount cloud)
{
    /// <summary>The state; for administrators of the installation.</summary>
    public async Task<CloudBackupState> StateAsync(CancellationToken ct = default)
    {
        if (!host.Actor.IsAdmin)
        {
            throw new BizException("forbidden", "backup.Error.Forbidden");
        }

        var plans = await db.BackupPlan.AsNoTracking().Where(p => p.Target!.Kind == BackupTargetKind.MatCloud).OrderByDescending(p => p.IsEnabled).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.AppId, p.Name, p.IsEnabled, p.NextRunAt, Target = p.Target!.Name }).ToListAsync(ct);

        // a backup of an earlier connection may lie in another account
        var since = plans.Count == 0 ? null : (await cloud.StatusAsync(ct)).Since?.UtcDateTime;
        (DateTime At, long Size)? ok = null;
        (DateTime At, string? Message)? failed = null;
        var shown = plans.FirstOrDefault();
        foreach (var plan in plans)
        {
            // a plan that wrote to a NAS before: its runs there say nothing about MatCloud
            var runs = db.BackupRun.AsNoTracking().Where(r => r.PlanId == plan.Id && r.TargetName == plan.Target && r.Status != BackupRunStatus.Running)
                .OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id);
            if (since is not null && await runs.Where(r => r.Status == BackupRunStatus.Ok && r.StartedAt >= since).Select(r => new { r.StartedAt, r.Size }).FirstOrDefaultAsync(ct) is { } last && (ok is null || last.StartedAt > ok.Value.At))
            {
                ok = (last.StartedAt, last.Size);
            }

            if (await runs.Select(r => new { r.Status, r.StartedAt, r.Message }).FirstOrDefaultAsync(ct) is { Status: BackupRunStatus.Failed } newest && (failed is null || newest.StartedAt > failed.Value.At))
            {
                failed = (newest.StartedAt, newest.Message);
                shown = plan;
            }
        }

        return new CloudBackupState(shown?.AppId, shown?.Name, shown is { IsEnabled: true } ? shown.NextRunAt : null, ok?.At, ok?.Size ?? 0, failed?.At, failed?.Message);
    }
}

/// <summary>
/// The point "Die Sicherung nach MatCloud ist fehlgeschlagen" of "Zu erledigen" (C-05), in every company: the backup belongs to the installation, a point
/// to a company. Only administrators see it. It goes with the next backup that succeeds. The words of MatCloud are on the page it leads to, not in it.
/// </summary>
internal sealed class CloudBackupTodos(CloudBackups backups) : ITodoSource
{
    /// <summary>The key of the point.</summary>
    public const string Key = "kernel.backup.cloud.failed";

    /// <summary>No role has this right, so nobody but an administrator of the installation sees the point.</summary>
    public const string AdministratorsOnly = "host.administrator";

    public string Module => "kernel";

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if ((await backups.StateAsync(ct)).FailedAt is null)
        {
            await sink.ResolveAsync(Key, ct);
            return;
        }

        await sink.RaiseAsync(
            new TodoSignal(Key, Module, "backup.cloud", "backup.Todo.CloudFailed")
            {
                ActionKey = "backup.Todo.Open",
                ActionHref = "/Settings/Backup",
                Icon = "archive",
                Severity = TodoSeverity.Warn,
                Permission = AdministratorsOnly,
            },
            ct);
    }
}
