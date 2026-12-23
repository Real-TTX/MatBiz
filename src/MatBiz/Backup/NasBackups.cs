using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Host.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Backup;

/// <summary>A day of the backups to a NAS.</summary>
/// <param name="Day">The day in the clock of the installation.</param>
/// <param name="Status">How the last run of the day ended; null for no run.</param>
internal sealed record NasDay(DateOnly Day, BackupRunStatus? Status);

/// <summary>How the backups to a NAS stand.</summary>
/// <param name="Days">The last seven days, the oldest first, today last.</param>
/// <param name="LastOkAt">When a backup succeeded last (UTC).</param>
/// <param name="LastOkSize">The size of that backup.</param>
/// <param name="FailedAt">When the newest run failed (UTC); null while it succeeded.</param>
internal sealed record NasBackupState(IReadOnlyList<NasDay> Days, DateTime? LastOkAt, long LastOkSize, DateTime? FailedAt);

/// <summary>
/// The backups to a NAS at a glance (C-10), from the runs in the database: for the card "NAS" of the connections. Asks nobody outside. A run belongs to a
/// NAS by its plan and the name of its target; a run whose plan is gone by the name alone.
/// </summary>
internal sealed class NasBackups(HostDbContext db, IBizHost host, BackupOptions options)
{
    /// <summary>The days of <see cref="NasBackupState.Days"/>.</summary>
    public const int Days = 7;

    /// <summary>The state; for administrators of the installation.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<NasBackupState> StateAsync(CancellationToken ct = default)
    {
        if (!host.Actor.IsAdmin)
        {
            throw new BizException("forbidden", "backup.Error.Forbidden");
        }

        var runs = db.BackupRun.AsNoTracking().Where(r => r.Status != BackupRunStatus.Running
            && (db.BackupPlan.Any(p => p.Id == r.PlanId && p.Target!.Kind == BackupTargetKind.Smb && p.Target.Name == r.TargetName)
                || (!db.BackupPlan.Any(p => p.Id == r.PlanId) && db.BackupTarget.Any(t => t.Kind == BackupTargetKind.Smb && t.Name == r.TargetName))));

        // a day more than shown: the day of the installation begins at another hour than the one of UTC
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var since = now.AddDays(-Days - 1);
        var recent = await runs.Where(r => r.StartedAt >= since).OrderBy(r => r.StartedAt).ThenBy(r => r.Id).Select(r => new { r.StartedAt, r.Status }).ToListAsync(ct);
        var ends = new Dictionary<DateOnly, BackupRunStatus>();
        foreach (var run in recent)
        {
            ends[DayOf(run.StartedAt)] = run.Status;
        }

        var today = DayOf(now);
        var days = Enumerable.Range(1 - Days, Days).Select(n => today.AddDays(n)).Select(d => new NasDay(d, ends.TryGetValue(d, out var status) ? status : null));

        var newest = runs.OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id);
        var ok = await newest.Where(r => r.Status == BackupRunStatus.Ok).Select(r => new { r.StartedAt, r.Size }).FirstOrDefaultAsync(ct);
        var last = await newest.Select(r => new { r.StartedAt, r.Status }).FirstOrDefaultAsync(ct);
        return new NasBackupState([.. days], ok?.StartedAt, ok?.Size ?? 0, last is { Status: BackupRunStatus.Failed } ? last.StartedAt : null);
    }

    private DateOnly DayOf(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), options.Zone));
}
