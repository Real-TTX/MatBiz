using MatBiz.Contracts.Backup;
using MatBiz.Kernel.Data;

namespace MatBiz.Host.Backup.Models;

/// <summary>
/// A place backups go to (schema <c>host</c>, K-19): a folder of the server or a share of a NAS. It belongs to the installation, not to a company.
/// Not in the change log (no client syncs it); audited, never the password.
/// </summary>
internal sealed class BackupTarget : BizEntity, INotInChangeLog
{
    public const int NameLength = 200;

    public const int PathLength = 1000;

    public const int HostLength = 253;

    public string Name { get; set; } = string.Empty;

    public BackupTargetKind Kind { get; set; } = BackupTargetKind.Smb;

    /// <summary>A folder: the path. A NAS: the folder inside the share.</summary>
    public string Path { get; set; } = string.Empty;

    public string? Host { get; set; }

    public int Port { get; set; } = 445;

    public string? Share { get; set; }

    public string? Domain { get; set; }

    public string? UserName { get; set; }

    /// <summary>The password, protected with data protection (purpose <c>MatBiz.Backup.Target.v1</c>).</summary>
    [NoAudit]
    public string? PasswordProtected { get; set; }
}

/// <summary>What is backed up, where to and when (schema <c>host</c>, K-19). Audited, never the passphrase.</summary>
internal sealed class BackupPlan : BizEntity, INotInChangeLog
{
    public string Name { get; set; } = string.Empty;

    public long TargetId { get; set; }

    public BackupTarget? Target { get; set; }

    public BackupScope Scope { get; set; } = BackupScope.DatabaseAndFiles;

    public BackupScheduleKind Schedule { get; set; } = BackupScheduleKind.Daily;

    /// <summary>Hourly: every N hours.</summary>
    public int IntervalHours { get; set; } = 6;

    /// <summary>Daily, weekly, monthly: the time of day in the clock of the installation.</summary>
    public TimeOnly TimeOfDay { get; set; } = new(2, 30);

    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Sunday;

    public int DayOfMonth { get; set; } = 1;

    public int KeepLast { get; set; } = 7;

    public int KeepDaily { get; set; }

    public int KeepWeekly { get; set; }

    public int KeepMonthly { get; set; }

    /// <summary>The passphrase of the files, protected with data protection (purpose <c>MatBiz.Backup.Plan.v1</c>), so that scheduled runs can use it.</summary>
    [NoAudit]
    public string? PassphraseProtected { get; set; }

    public bool IsEnabled { get; set; } = true;

    /// <summary>When it runs next (UTC); null while nobody planned it yet.</summary>
    [NoAudit]
    public DateTime? NextRunAt { get; set; }

    /// <summary>Failed runs in a row: they are tried again soon, three times.</summary>
    [NoAudit]
    public int FailedAttempts { get; set; }

    public BackupTiming Timing => new(Schedule, IntervalHours, TimeOfDay, DayOfWeek, DayOfMonth);
}

/// <summary>A run of a plan or a backup by hand (schema <c>host</c>, K-19): no audit of its own (the service writes one entry), removed after 90 days.</summary>
internal sealed class BackupRun : BizEntity, INotInChangeLog, INotAudited
{
    public const int MessageLength = 2000;

    public long? PlanId { get; set; }

    public string? PlanName { get; set; }

    public string TargetName { get; set; } = string.Empty;

    public string? FileName { get; set; }

    public long Size { get; set; }

    public BackupRunStatus Status { get; set; } = BackupRunStatus.Running;

    public string? Message { get; set; }

    public DateTime StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    public bool Manual { get; set; }
}
