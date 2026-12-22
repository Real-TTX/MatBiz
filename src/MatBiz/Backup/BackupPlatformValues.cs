using MatBiz.Contracts.Backup;
using MatBiz.Host.Data;
using MatBiz.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Backup;

/// <summary>
/// The backup for the platform (C-01): the tile <c>lastBackup</c> (when the last backup succeeded, <c>error</c> while the newest run failed) and
/// <c>degraded</c> while the last scheduled run failed.
/// </summary>
internal sealed class BackupPlatformValues(HostDbContext db) : IPlatformStateSource, IPlatformHealthSource
{
    public string Module => string.Empty;

    public async Task<IReadOnlyList<PlatformValue>> ReadAsync(CancellationToken ct = default)
    {
        var lastOk = await db.BackupRun.AsNoTracking().Where(r => r.Status == BackupRunStatus.Ok)
            .OrderByDescending(r => r.StartedAt).Select(r => (DateTime?)(r.FinishedAt ?? r.StartedAt)).FirstOrDefaultAsync(ct);
        var newest = await db.BackupRun.AsNoTracking().Where(r => r.Status != BackupRunStatus.Running)
            .OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id).Select(r => (BackupRunStatus?)r.Status).FirstOrDefaultAsync(ct);
        return
        [
            new("lastBackup", "platform.Value.LastBackup", PlatformValueKinds.Time, "archive", lastOk is { } at ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)) : null)
            {
                Level = newest == BackupRunStatus.Failed ? "error" : lastOk is null ? "warn" : "ok",
            },
        ];
    }

    public async Task<IReadOnlyList<PlatformProblem>> CheckAsync(CancellationToken ct = default)
    {
        var last = await db.BackupRun.AsNoTracking().Where(r => !r.Manual && r.Status != BackupRunStatus.Running)
            .OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id).Select(r => new { r.Status, r.PlanName }).FirstOrDefaultAsync(ct);
        return last?.Status == BackupRunStatus.Failed
            ? [new PlatformProblem("backup", "platform.Health.BackupFailed", last.PlanName ?? string.Empty)]
            : [];
    }
}
