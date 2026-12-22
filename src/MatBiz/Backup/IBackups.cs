using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Lists;

namespace MatBiz.Host.Backup;

/// <summary>
/// Backup and restore of the whole installation (K-19): every schema of the database, the key ring, the platform's connection data and, when the
/// scope says so, every stored file. Only for an administrator of the installation; never two runs, or a run and a restore, at the same time
/// (<see cref="BackupErrors.Busy"/>).
/// </summary>
public interface IBackups
{
    /// <summary>The state at a glance.</summary>
    Task<BackupStatusDto> StatusAsync(CancellationToken ct = default);

    /// <summary>The runs, newest first.</summary>
    Task<PageResult<BackupRunDto>> RunsAsync(PageQuery query, CancellationToken ct = default);

    /// <summary>Runs a plan now; a failure is a run too (status <see cref="BackupRunStatus.Failed"/>).</summary>
    Task<BackupRunDto> RunNowAsync(Guid planId, CancellationToken ct = default);

    /// <summary>Makes a backup to download, without a target; encrypted when there is a passphrase. The caller disposes it.</summary>
    Task<BackupDownload> CreateDownloadAsync(BackupScope scope, string? passphrase, CancellationToken ct = default);

    /// <summary>The backups at a target, newest first.</summary>
    Task<IReadOnlyList<BackupFileDto>> ListFilesAsync(Guid targetId, CancellationToken ct = default);

    /// <summary>The safety copies made before earlier restores, newest first.</summary>
    Task<IReadOnlyList<BackupFileDto>> SafetyCopiesAsync(CancellationToken ct = default);

    /// <summary>Takes an uploaded backup into the temporary folder, decrypts it and reads its description; nothing changes yet.</summary>
    Task<StagedBackupDto> StageAsync(Stream file, string? passphrase, CancellationToken ct = default);

    /// <summary>The same with a backup at a target.</summary>
    Task<StagedBackupDto> StageFromTargetAsync(Guid targetId, string fileName, string? passphrase, CancellationToken ct = default);

    /// <summary>The same with a safety copy.</summary>
    Task<StagedBackupDto> StageSafetyCopyAsync(string fileName, CancellationToken ct = default);

    /// <summary>A staged backup again (the page of the confirmation); null when the token is unknown or too old.</summary>
    Task<StagedBackupDto?> StagedAsync(string token, CancellationToken ct = default);

    /// <summary>Drops a staged backup nobody goes on with.</summary>
    Task DiscardAsync(string token, CancellationToken ct = default);

    /// <summary>
    /// Restores a staged backup: first a safety copy of the current state, then the database in one transaction, then the files (only added),
    /// the missing keys and the platform's connection data; afterwards every session is ended.
    /// </summary>
    Task<RestoreResultDto> RestoreAsync(string token, RestoreOptions options, CancellationToken ct = default);

    /// <summary>Runs every plan that is due (the scheduler, every minute); nothing while a run or a restore is going on.</summary>
    Task RunDueAsync(CancellationToken ct = default);
}

/// <summary>The targets of the backup (only for an administrator of the installation).</summary>
public interface IBackupTargets
{
    /// <summary>The kinds a target can have in this installation.</summary>
    IReadOnlyList<BackupTargetKind> Kinds { get; }

    Task<IReadOnlyList<BackupTargetDto>> ListAsync(CancellationToken ct = default);

    Task<BackupTargetDto?> FindAsync(Guid id, CancellationToken ct = default);

    /// <summary>Creates (<paramref name="id"/> null) or changes a target; <paramref name="revision"/> is the one the person saw.</summary>
    Task<BackupTargetDto> SaveAsync(Guid? id, BackupTargetInput input, long? revision, CancellationToken ct = default);

    /// <summary>Deletes a target no plan uses; the backups there stay.</summary>
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>Tries the target: can a file be written there? The answer in words.</summary>
    Task<BackupCheckDto> CheckAsync(Guid id, CancellationToken ct = default);
}

/// <summary>The plans of the backup (only for an administrator of the installation).</summary>
public interface IBackupPlans
{
    Task<IReadOnlyList<BackupPlanDto>> ListAsync(CancellationToken ct = default);

    Task<BackupPlanDto?> FindAsync(Guid id, CancellationToken ct = default);

    /// <summary>Creates (<paramref name="id"/> null) or changes a plan and plans its next run; <paramref name="revision"/> is the one the person saw.</summary>
    Task<BackupPlanDto> SaveAsync(Guid? id, BackupPlanInput input, long? revision, CancellationToken ct = default);

    /// <summary>Deletes a plan; its backups at the target and its runs stay.</summary>
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
