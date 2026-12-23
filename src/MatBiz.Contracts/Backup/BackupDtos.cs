namespace MatBiz.Contracts.Backup;

/// <summary>What kind of place backups are written to. A kind without a store of its own comes from a provider (MatCloud, C-05).</summary>
public enum BackupTargetKind
{
    /// <summary>A folder of the server: outside the data folder, or <c>{data}/backups</c>.</summary>
    Local = 0,

    /// <summary>A folder on a share of a NAS (SMB 2/3).</summary>
    Smb = 1,

    /// <summary>The storage of MatCloud (C-05).</summary>
    MatCloud = 2,
}

/// <summary>What a backup holds.</summary>
public enum BackupScope
{
    /// <summary>Every schema of the database, the key ring and the platform's connection data.</summary>
    Database = 0,

    /// <summary>All of <see cref="Database"/> and every stored file (<c>{data}/files</c>).</summary>
    DatabaseAndFiles = 1,
}

/// <summary>How often a plan runs.</summary>
public enum BackupScheduleKind
{
    /// <summary>Every few hours.</summary>
    Hourly = 0,

    Daily = 1,

    Weekly = 2,

    Monthly = 3,
}

/// <summary>The state of a run.</summary>
public enum BackupRunStatus
{
    Running = 0,

    Ok = 1,

    Failed = 2,
}

/// <summary>The fixed codes of the errors of backup and restore (<see cref="BizException.Code"/>).</summary>
public static class BackupErrors
{
    /// <summary>A backup or a restore is running already.</summary>
    public const string Busy = "backup_busy";

    /// <summary>The file is no backup of MatBiz, is damaged, or the input is not valid.</summary>
    public const string Invalid = "backup_invalid";

    /// <summary>The backup comes from a newer version of MatBiz.</summary>
    public const string NewerVersion = "backup_newer_version";

    /// <summary>The passphrase of an encrypted backup is missing or wrong.</summary>
    public const string WrongPassphrase = "backup_wrong_passphrase";

    /// <summary>The target cannot be reached, read or written.</summary>
    public const string TargetUnreachable = "backup_target_unreachable";

    /// <summary>A plan for MatCloud has no password: only encrypted backups leave the server (C-05).</summary>
    public const string CloudNeedsPassword = "backup_cloud_needs_password";
}

/// <summary>The state of the backups at a glance.</summary>
/// <param name="LastOk">The newest run that worked; null for none.</param>
/// <param name="LastFailed">The newest run that failed; null for none.</param>
/// <param name="NextRun">When the next plan is due (UTC); null when no plan is on.</param>
/// <param name="IsBusy">Whether a backup or a restore is running right now.</param>
public sealed record BackupStatusDto(BackupRunDto? LastOk, BackupRunDto? LastFailed, DateTime? NextRun, bool IsBusy);

/// <summary>A run of a plan, or a backup made by hand.</summary>
/// <param name="Id">The run.</param>
/// <param name="PlanId">The plan; null for a backup by hand without a plan.</param>
/// <param name="PlanName">The name of the plan when it ran.</param>
/// <param name="TargetName">The name of the target when it ran.</param>
/// <param name="FileName">The name of the file at the target; null when it failed before.</param>
/// <param name="Size">The size of the file in bytes.</param>
/// <param name="Status">Running, ok or failed.</param>
/// <param name="Message">What went wrong, or what was removed afterwards.</param>
/// <param name="StartedAt">When it started (UTC).</param>
/// <param name="FinishedAt">When it ended (UTC); null while it runs.</param>
/// <param name="Manual">Whether a person started it.</param>
public sealed record BackupRunDto(
    Guid Id,
    Guid? PlanId,
    string? PlanName,
    string TargetName,
    string? FileName,
    long Size,
    BackupRunStatus Status,
    string? Message,
    DateTime StartedAt,
    DateTime? FinishedAt,
    bool Manual);

/// <summary>A place backups are written to. Never the password.</summary>
public sealed record BackupTargetDto
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required BackupTargetKind Kind { get; init; }

    /// <summary>A folder: the path of the server. A NAS: the folder inside the share (empty: its top).</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>The server of a NAS (name or address).</summary>
    public string? Host { get; init; }

    /// <summary>The port of the server (445).</summary>
    public int Port { get; init; } = 445;

    /// <summary>The share (Freigabe) of a NAS.</summary>
    public string? Share { get; init; }

    public string? Domain { get; init; }

    public string? UserName { get; init; }

    /// <summary>Whether a password is stored.</summary>
    public bool HasPassword { get; init; }

    public required long Revision { get; init; }
}

/// <summary>What a person enters for a target.</summary>
public sealed record BackupTargetInput
{
    public string? Name { get; init; }

    public BackupTargetKind Kind { get; init; } = BackupTargetKind.Smb;

    public string? Path { get; init; }

    public string? Host { get; init; }

    public int Port { get; init; } = 445;

    public string? Share { get; init; }

    public string? Domain { get; init; }

    public string? UserName { get; init; }

    /// <summary>A new password; null or empty keeps the stored one.</summary>
    public string? Password { get; init; }
}

/// <summary>When a plan runs: the kind and its values (the times in the clock of the installation).</summary>
/// <param name="Kind">How often.</param>
/// <param name="IntervalHours">Hourly: every N hours (1 … 168).</param>
/// <param name="TimeOfDay">Daily, weekly, monthly: the time of day.</param>
/// <param name="DayOfWeek">Weekly: the day.</param>
/// <param name="DayOfMonth">Monthly: the day (1 … 31; a shorter month runs on its last day).</param>
public sealed record BackupTiming(BackupScheduleKind Kind, int IntervalHours, TimeOnly TimeOfDay, DayOfWeek DayOfWeek, int DayOfMonth)
{
    /// <summary>Daily at 02:30.</summary>
    public static BackupTiming Default { get; } = new(BackupScheduleKind.Daily, 6, new TimeOnly(2, 30), DayOfWeek.Sunday, 1);
}

/// <summary>Which backups of a plan are kept; the rules add up, all 0 keeps everything.</summary>
/// <param name="KeepLast">The newest N.</param>
/// <param name="KeepDaily">The newest of each of the last N days.</param>
/// <param name="KeepWeekly">The newest of each of the last N weeks.</param>
/// <param name="KeepMonthly">The newest of each of the last N months.</param>
public sealed record BackupRetentionRules(int KeepLast, int KeepDaily, int KeepWeekly, int KeepMonthly);

/// <summary>A plan: what is backed up, where to and when. Never the passphrase.</summary>
public sealed record BackupPlanDto
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required Guid TargetId { get; init; }

    public required string TargetName { get; init; }

    public required BackupScope Scope { get; init; }

    public required BackupTiming Timing { get; init; }

    public required BackupRetentionRules Retention { get; init; }

    /// <summary>Whether its backups are encrypted with a passphrase.</summary>
    public bool Encrypted { get; init; }

    public bool IsEnabled { get; init; } = true;

    /// <summary>When it runs next (UTC); null while it is off.</summary>
    public DateTime? NextRunAt { get; init; }

    public required long Revision { get; init; }
}

/// <summary>What a person enters for a plan.</summary>
public sealed record BackupPlanInput
{
    public string? Name { get; init; }

    public Guid? TargetId { get; init; }

    public BackupScope Scope { get; init; } = BackupScope.DatabaseAndFiles;

    public BackupTiming Timing { get; init; } = BackupTiming.Default;

    public BackupRetentionRules Retention { get; init; } = new(7, 0, 0, 0);

    /// <summary>A new passphrase; null or empty keeps the stored one (or none).</summary>
    public string? Passphrase { get; init; }

    /// <summary>Removes the stored passphrase: the next backups are not encrypted.</summary>
    public bool RemovePassphrase { get; init; }

    public bool IsEnabled { get; init; } = true;
}

/// <summary>A backup file at a target.</summary>
/// <param name="Name">Its name (<c>matbiz-…-yyyyMMdd-HHmmss.mbbackup</c>).</param>
/// <param name="CreatedUtc">When it was written (UTC).</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="Encrypted">Whether it is encrypted (<c>.mbbackup.enc</c>).</param>
public sealed record BackupFileDto(string Name, DateTime CreatedUtc, long Size, bool Encrypted)
{
    /// <summary>What names it at its target: the name, or the name with an id where several installations write to one place (MatCloud, C-05).</summary>
    public string Key { get; init; } = Name;

    /// <summary>The device that made it, at a target several installations write to; null elsewhere.</summary>
    public string? Device { get; init; }
}

/// <summary>A table in a backup.</summary>
/// <param name="Schema">Its schema without the prefix of the installation (<c>kernel</c>, <c>host</c>, <c>sample</c>).</param>
/// <param name="Name">The table.</param>
/// <param name="Columns">The columns, in the order of the data.</param>
/// <param name="Rows">How many rows.</param>
/// <param name="Entry">Where its data lies in the archive (<c>db/&lt;schema&gt;.&lt;table&gt;.bin</c>).</param>
public sealed record BackupTableDto(string Schema, string Name, IReadOnlyList<string> Columns, long Rows, string Entry);

/// <summary>A stored file in a backup.</summary>
/// <param name="Key">Its path below <c>{data}/files</c>.</param>
/// <param name="Entry">Where it lies in the archive (<c>files/…</c>).</param>
/// <param name="Sha256">The SHA-256 of its content, lower case hex.</param>
/// <param name="Size">Its size in bytes.</param>
public sealed record BackupFileEntryDto(string Key, string Entry, string Sha256, long Size);

/// <summary>The description of a backup (<c>manifest.json</c>, format 2).</summary>
/// <param name="Format">The format of the archive (2).</param>
/// <param name="App">The app (<c>MatBiz</c>).</param>
/// <param name="AppVersion">The version of MatBiz that made it.</param>
/// <param name="CreatedUtc">When it was made (UTC).</param>
/// <param name="Scope">What it holds.</param>
/// <param name="SchemaPrefix">The prefix of the schemas of the installation that made it (empty for the standalone MatBiz).</param>
/// <param name="Migrations">The newest migration of every history, by schema (without the prefix).</param>
/// <param name="Tables">Every table with its columns and rows.</param>
/// <param name="Files">Every stored file.</param>
/// <param name="HasKeys">Whether the key ring is in it (<c>keys/</c>).</param>
/// <param name="HasPlatform">Whether the platform's connection data are in it (<c>platform/</c>).</param>
/// <param name="Problems">Files that could not be read while it was made.</param>
public sealed record BackupManifestDto(
    int Format,
    string App,
    string AppVersion,
    DateTime CreatedUtc,
    BackupScope Scope,
    string SchemaPrefix,
    IReadOnlyDictionary<string, string> Migrations,
    IReadOnlyList<BackupTableDto> Tables,
    IReadOnlyList<BackupFileEntryDto> Files,
    bool HasKeys,
    bool HasPlatform,
    IReadOnlyList<string> Problems);

/// <summary>A backup brought into the temporary folder, decrypted and read, waiting for the confirmation.</summary>
/// <param name="Token">What names it in the next step.</param>
/// <param name="Manifest">What is in it.</param>
public sealed record StagedBackupDto(string Token, BackupManifestDto Manifest);

/// <summary>What a restore brings back besides the database (which always comes back whole).</summary>
/// <param name="Files">The stored files (only added, never deleted).</param>
/// <param name="Settings">The keys of the key ring that are missing here and the platform's connection data.</param>
public sealed record RestoreOptions(bool Files = true, bool Settings = true);

/// <summary>What a restore did.</summary>
/// <param name="Tables">The tables that came back.</param>
/// <param name="Rows">Their rows.</param>
/// <param name="Files">The files that were added.</param>
/// <param name="SafetyCopy">The name of the safety copy of the state before (in <c>{data}/backups/safety</c>).</param>
/// <param name="Notes">What did not come back, and what to do now.</param>
public sealed record RestoreResultDto(int Tables, long Rows, int Files, string? SafetyCopy, IReadOnlyList<string> Notes);

/// <summary>The answer of a check of a target, in words.</summary>
/// <param name="Ok">Whether a file can be written there.</param>
/// <param name="Message">What was found, or what is wrong.</param>
public sealed record BackupCheckDto(bool Ok, string Message);

/// <summary>A backup to download: its name and its content (a temporary file that goes away when the stream is closed).</summary>
public sealed class BackupDownload(string fileName, Stream content) : IAsyncDisposable, IDisposable
{
    /// <summary>The file name (<c>matbiz-download-yyyyMMdd-HHmmss.mbbackup</c>, <c>.enc</c> when encrypted).</summary>
    public string FileName { get; } = fileName;

    /// <summary>The content.</summary>
    public Stream Content { get; } = content;

    public void Dispose() => Content.Dispose();

    public ValueTask DisposeAsync() => Content.DisposeAsync();
}
