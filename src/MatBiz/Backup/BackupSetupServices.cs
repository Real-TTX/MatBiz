using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup.Models;
using MatBiz.Host.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Backup;

/// <summary>The targets of the backup behind <see cref="IBackupTargets"/>: their rules (a name, a server and a share for a NAS, a folder outside the data folder) and the check.</summary>
internal sealed class BackupTargetService(
    HostDbContext db, IBizHost host, BackupStoreFactory stores, IEnumerable<IBackupStoreProvider> providers, BackupSecrets secrets, BackupPaths paths) : IBackupTargets
{
    public IReadOnlyList<BackupTargetKind> Kinds => [.. stores.Kinds.Except(providers.Where(p => !p.IsAvailable).Select(p => p.Kind))];

    public async Task<IReadOnlyList<BackupTargetDto>> ListAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        var rows = await db.BackupTarget.AsNoTracking().OrderBy(t => t.Name).ThenBy(t => t.Id).ToListAsync(ct);
        return [.. rows.Select(Dto)];
    }

    public async Task<BackupTargetDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        RequireAdmin();
        var row = await db.BackupTarget.AsNoTracking().FirstOrDefaultAsync(t => t.AppId == id, ct);
        return row is null ? null : Dto(row);
    }

    public async Task<BackupTargetDto> SaveAsync(Guid? id, BackupTargetInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireAdmin();
        BackupTarget target;
        if (id is { } existing)
        {
            target = await db.BackupTarget.FirstOrDefaultAsync(t => t.AppId == existing, ct) ?? throw BackupService.NotFound();
            db.ExpectRevision(target, revision);
        }
        else
        {
            target = new BackupTarget();
            db.BackupTarget.Add(target);
        }

        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.NameRequired") { Field = nameof(input.Name) };
        }

        // a target that is there keeps its kind, also while MatCloud is not connected
        if (!Kinds.Contains(input.Kind) && (id is null || target.Kind != input.Kind))
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.KindUnknown") { Field = nameof(input.Kind) };
        }

        var isCloud = input.Kind == BackupTargetKind.MatCloud;
        if (isCloud && id is not null && await db.BackupPlan.AnyAsync(p => p.TargetId == target.Id && (p.PassphraseProtected == null || p.PassphraseProtected == ""), ct))
        {
            throw new BizException(BackupErrors.CloudNeedsPassword, "backup.Error.CloudNeedsPassword") { Field = nameof(input.Kind) };
        }

        // the runs and backups of its plans belong to the place they went to
        if (id is not null && target.Kind != input.Kind && (isCloud || target.Kind == BackupTargetKind.MatCloud))
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.CloudKindStays") { Field = nameof(input.Kind) };
        }

        // MatCloud needs nothing but the name: the account is the one of the connection
        var path = isCloud ? string.Empty : input.Path?.Trim() ?? string.Empty;
        if (input.Kind == BackupTargetKind.Smb)
        {
            if (string.IsNullOrWhiteSpace(input.Host))
            {
                throw new BizException(BackupErrors.Invalid, "backup.Error.HostRequired") { Field = nameof(input.Host) };
            }

            if (string.IsNullOrWhiteSpace(input.Share))
            {
                throw new BizException(BackupErrors.Invalid, "backup.Error.ShareRequired") { Field = nameof(input.Share) };
            }
        }

        if (input.Kind == BackupTargetKind.Local && !paths.IsAllowedLocal(path))
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.PathInData") { Field = nameof(input.Path) };
        }

        if (input.Port is < 1 or > 65535)
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.Port") { Field = nameof(input.Port) };
        }

        var before = target.Name;
        target.Name = Cut(name, BackupTarget.NameLength);
        target.Kind = input.Kind;
        target.Path = Cut(path, BackupTarget.PathLength);
        target.Host = isCloud ? null : Optional(input.Host, BackupTarget.HostLength);
        target.Port = input.Port;
        target.Share = isCloud ? null : Optional(input.Share, BackupTarget.NameLength);
        target.Domain = isCloud ? null : Optional(input.Domain, BackupTarget.NameLength);
        target.UserName = isCloud ? null : Optional(input.UserName, BackupTarget.NameLength);
        if (isCloud)
        {
            target.PasswordProtected = null;
        }
        else if (!string.IsNullOrEmpty(input.Password))
        {
            target.PasswordProtected = secrets.ProtectPassword(input.Password);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        if (id is not null && target.Name != before)
        {
            // a run knows its target by the name: what went there stays what went there, also under the new name
            await db.BackupRun.Where(r => r.TargetName == before && db.BackupPlan.Any(p => p.Id == r.PlanId && p.TargetId == target.Id))
                .ExecuteUpdateAsync(r => r.SetProperty(x => x.TargetName, target.Name), ct);
        }

        await tx.CommitAsync(ct);
        return Dto(target);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        RequireAdmin();
        var target = await db.BackupTarget.FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw BackupService.NotFound();
        if (await db.BackupPlan.AnyAsync(p => p.TargetId == target.Id, ct))
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.TargetInUse");
        }

        db.BackupTarget.Remove(target);
        await db.SaveChangesAsync(ct);
    }

    public async Task<BackupCheckDto> CheckAsync(Guid id, CancellationToken ct = default)
    {
        RequireAdmin();
        var target = await db.BackupTarget.AsNoTracking().FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw BackupService.NotFound();
        try
        {
            return await stores.Create(new BackupTargetSettings(
                target.Name, target.Kind, target.Path, target.Host, target.Port, target.Share, target.Domain, target.UserName, secrets.UnprotectPassword(target.PasswordProtected)))
                .CheckAsync(ct);
        }
        catch (Exception ex) when (ex is BackupStoreException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            return new BackupCheckDto(false, ex is System.Security.Cryptography.CryptographicException ? Text.T("backup.Error.PasswordUnreadable") : ex.Message);
        }
    }

    private static BackupTargetDto Dto(BackupTarget t) => new()
    {
        Id = t.AppId,
        Name = t.Name,
        Kind = t.Kind,
        Path = t.Path,
        Host = t.Host,
        Port = t.Port,
        Share = t.Share,
        Domain = t.Domain,
        UserName = t.UserName,
        HasPassword = !string.IsNullOrEmpty(t.PasswordProtected),
        Revision = t.Revision,
    };

    private void RequireAdmin()
    {
        if (!host.Actor.IsAdmin)
        {
            throw new BizException("forbidden", "backup.Error.Forbidden");
        }
    }

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];

    private static string? Optional(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : Cut(value.Trim(), max);
}

/// <summary>The plans of the backup behind <see cref="IBackupPlans"/>: their rules and the next run.</summary>
internal sealed class BackupPlanService(HostDbContext db, IBizHost host, BackupSecrets secrets, BackupOptions options) : IBackupPlans
{
    public async Task<IReadOnlyList<BackupPlanDto>> ListAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        var rows = await db.BackupPlan.AsNoTracking().Include(p => p.Target).OrderBy(p => p.Name).ThenBy(p => p.Id).ToListAsync(ct);
        return [.. rows.Select(Dto)];
    }

    public async Task<BackupPlanDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        RequireAdmin();
        var row = await db.BackupPlan.AsNoTracking().Include(p => p.Target).FirstOrDefaultAsync(p => p.AppId == id, ct);
        return row is null ? null : Dto(row);
    }

    public async Task<BackupPlanDto> SaveAsync(Guid? id, BackupPlanInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireAdmin();
        BackupPlan plan;
        if (id is { } existing)
        {
            plan = await db.BackupPlan.Include(p => p.Target).FirstOrDefaultAsync(p => p.AppId == existing, ct) ?? throw BackupService.NotFound();
            db.ExpectRevision(plan, revision);
        }
        else
        {
            plan = new BackupPlan();
            db.BackupPlan.Add(plan);
        }

        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.NameRequired") { Field = nameof(input.Name) };
        }

        // the name is in the file names, where a person tells the backups of the plans apart
        var slug = BackupNames.Slug(name);
        var others = await db.BackupPlan.AsNoTracking().Where(p => p.Id != plan.Id).OrderBy(p => p.Id).Select(p => p.Name).ToListAsync(ct);
        if (others.FirstOrDefault(o => BackupNames.Slug(o) == slug) is { } taken)
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.NameTaken", taken) { Field = nameof(input.Name) };
        }

        var target = input.TargetId is { } targetId ? await db.BackupTarget.FirstOrDefaultAsync(t => t.AppId == targetId, ct) : null;
        if (target is null)
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.TargetRequired") { Field = nameof(input.TargetId) };
        }

        var timing = input.Timing ?? BackupTiming.Default;
        if (!Enum.IsDefined(timing.Kind) || !Enum.IsDefined(timing.DayOfWeek))
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.Schedule") { Field = "Schedule" };
        }

        if (timing.Kind == BackupScheduleKind.Hourly && timing.IntervalHours is < 1 or > 168)
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.Interval") { Field = "IntervalHours" };
        }

        if (timing.Kind == BackupScheduleKind.Monthly && timing.DayOfMonth is < 1 or > 31)
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.DayOfMonth") { Field = "DayOfMonth" };
        }

        var keep = input.Retention ?? new BackupRetentionRules(7, 0, 0, 0);
        if (keep.KeepLast < 0 || keep.KeepDaily < 0 || keep.KeepWeekly < 0 || keep.KeepMonthly < 0)
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.Keep") { Field = "KeepLast" };
        }

        if (!Enum.IsDefined(input.Scope))
        {
            throw new BizException(BackupErrors.Invalid, "backup.Error.Scope") { Field = "Scope" };
        }

        // MatCloud never gets a readable backup: the password is no advice there (C-05)
        if (target.Kind == BackupTargetKind.MatCloud && string.IsNullOrEmpty(input.Passphrase) && (input.RemovePassphrase || string.IsNullOrEmpty(plan.PassphraseProtected)))
        {
            throw new BizException(BackupErrors.CloudNeedsPassword, "backup.Error.CloudNeedsPassword") { Field = nameof(input.Passphrase) };
        }

        plan.Name = name.Length <= BackupTarget.NameLength ? name : name[..BackupTarget.NameLength];
        plan.TargetId = target.Id;
        plan.Target = target;
        plan.Scope = input.Scope;
        plan.Schedule = timing.Kind;
        plan.IntervalHours = Math.Clamp(timing.IntervalHours, 1, 168);
        plan.TimeOfDay = timing.TimeOfDay;
        plan.DayOfWeek = timing.DayOfWeek;
        plan.DayOfMonth = Math.Clamp(timing.DayOfMonth, 1, 31);
        (plan.KeepLast, plan.KeepDaily, plan.KeepWeekly, plan.KeepMonthly) = (keep.KeepLast, keep.KeepDaily, keep.KeepWeekly, keep.KeepMonthly);
        if (input.RemovePassphrase && target.Kind != BackupTargetKind.MatCloud)
        {
            plan.PassphraseProtected = null;
        }
        else if (!string.IsNullOrEmpty(input.Passphrase))
        {
            plan.PassphraseProtected = secrets.ProtectPassphrase(input.Passphrase);
        }

        plan.IsEnabled = input.IsEnabled;
        plan.FailedAttempts = 0;
        plan.NextRunAt = plan.IsEnabled ? BackupSchedule.Next(plan.Timing, host.Clock.GetUtcNow().UtcDateTime, options.Zone) : null;
        await db.SaveChangesAsync(ct);
        return Dto(plan);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        RequireAdmin();
        var plan = await db.BackupPlan.FirstOrDefaultAsync(p => p.AppId == id, ct) ?? throw BackupService.NotFound();
        db.BackupPlan.Remove(plan);
        await db.SaveChangesAsync(ct);
    }

    private static BackupPlanDto Dto(BackupPlan p) => new()
    {
        Id = p.AppId,
        Name = p.Name,
        TargetId = p.Target?.AppId ?? Guid.Empty,
        TargetName = p.Target?.Name ?? string.Empty,
        Scope = p.Scope,
        Timing = p.Timing,
        Retention = new BackupRetentionRules(p.KeepLast, p.KeepDaily, p.KeepWeekly, p.KeepMonthly),
        Encrypted = !string.IsNullOrEmpty(p.PassphraseProtected),
        IsEnabled = p.IsEnabled,
        NextRunAt = p.IsEnabled ? p.NextRunAt : null,
        Revision = p.Revision,
    };

    private void RequireAdmin()
    {
        if (!host.Actor.IsAdmin)
        {
            throw new BizException("forbidden", "backup.Error.Forbidden");
        }
    }
}
