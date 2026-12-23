using System.IO.Compression;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Lists;
using MatBiz.Host.Backup.Models;
using MatBiz.Host.Data;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatPlatform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Host.Backup;

/// <summary>
/// Makes backups and restores them (port of generation 2's <c>BackupService</c>, behind <see cref="IBackups"/>). A backup is one zip:
/// <c>manifest.json</c> (format 2), the tables of every schema (<c>db/</c>), the key ring (<c>keys/</c>), the platform's connection data
/// (<c>platform/</c>) and, when the scope says so, every stored file (<c>files/</c>); encrypted with a passphrase when there is one. A restore
/// first writes a safety copy of the current state to <c>{data}/backups/safety</c>, then replaces the database in one transaction, then adds
/// the files that are missing, and ends every session.
/// </summary>
internal sealed class BackupService(
    HostDbContext db,
    IBizHost host,
    BackupLock gate,
    DatabaseArchive database,
    BackupStoreFactory stores,
    BackupPaths paths,
    BackupSecrets secrets,
    BackupOptions options,
    BizDataOptions data,
    BizMigrator migrator,
    ModuleStartup modules,
    IEnumerable<IDatabaseCache> caches,
    TodoRefresher todos,
    IAuditLog audit,
    ILogger<BackupService> logger) : IBackups
{
    /// <summary>The format of the archive this version writes and reads.</summary>
    public const int FormatVersion = 2;

    /// <summary>The app in the manifest.</summary>
    public const string AppName = "MatBiz";

    /// <summary>How long runs are kept.</summary>
    public static readonly TimeSpan RunsKept = TimeSpan.FromDays(90);

    /// <summary>How many safety copies are kept.</summary>
    public const int SafetyCopiesKept = 3;

    private const string StagedPrefix = "mb-restore-";
    private const string RawPrefix = "mb-raw-";
    private const string WorkPrefix = "mb-backup-";

    /// <summary>A file of a run or a download that is older than this belongs to a process that ended in the middle: an upload may take two hours.</summary>
    private static readonly TimeSpan WorkKept = TimeSpan.FromHours(6);

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------------------------------------------------- overview

    public async Task<BackupStatusDto> StatusAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        var lastOk = await db.BackupRun.AsNoTracking().Where(r => r.Status == BackupRunStatus.Ok).OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        var lastFailed = await db.BackupRun.AsNoTracking().Where(r => r.Status == BackupRunStatus.Failed).OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        var next = await db.BackupPlan.AsNoTracking().Where(p => p.IsEnabled && p.NextRunAt != null).MinAsync(p => p.NextRunAt, ct);
        return new BackupStatusDto(lastOk is null ? null : await DtoAsync(lastOk, ct), lastFailed is null ? null : await DtoAsync(lastFailed, ct), next, gate.IsBusy);
    }

    public async Task<PageResult<BackupRunDto>> RunsAsync(PageQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        RequireAdmin();
        var page = query.Normalized();
        var total = await db.BackupRun.CountAsync(ct);
        var rows = await db.BackupRun.AsNoTracking().OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var plans = await PlanIdsAsync(rows, ct);
        return new PageResult<BackupRunDto>([.. rows.Select(r => Dto(r, plans))], total, total, page.Page, page.PageSize);
    }

    // ------------------------------------------------------------------------------------------------------------- making a backup

    public async Task<BackupRunDto> RunNowAsync(Guid planId, CancellationToken ct = default)
    {
        RequireAdmin();
        var plan = await db.BackupPlan.Include(p => p.Target).FirstOrDefaultAsync(p => p.AppId == planId, ct) ?? throw NotFound();
        using var entered = gate.TryEnter() ?? throw Busy();

        // once begun it runs to the end: an upload may take longer than somebody waits on the page
        var run = await RunPlanAsync(plan, manual: true, CancellationToken.None);
        return await DtoAsync(run, CancellationToken.None);
    }

    public async Task<BackupDownload> CreateDownloadAsync(BackupScope scope, string? passphrase, CancellationToken ct = default)
    {
        RequireAdmin();
        string file;
        using (gate.TryEnter() ?? throw Busy())
        {
            file = await CreateFileAsync(scope, passphrase, ct);
        }

        var name = BackupNames.Make("download", Now, !string.IsNullOrEmpty(passphrase));
        await audit.WriteAsync("backup.downloaded", null, name, ct);
        return new BackupDownload(name, new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose));
    }

    public async Task RunDueAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        if (gate.IsBusy)
        {
            return;
        }

        // a restore nobody went on with is the readable backup, and what a process left behind that ended in the middle is as large (C-05)
        try
        {
            CleanTemp(WorkKept, WorkPrefix, MatCloudBackupStore.TempPrefix, StagedPrefix, RawPrefix);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // clearing up never keeps a plan from running: the run fails for the same reason, where people see it
            logger.LogWarning(ex, "The temporary folder of the backups could not be cleared up.");
        }

        await EndInterruptedAsync(ct);

        var now = Now;
        var due = await db.BackupPlan.AsNoTracking().Where(p => p.IsEnabled && (p.NextRunAt == null || p.NextRunAt <= now)).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(ct);
        foreach (var id in due)
        {
            using var entered = gate.TryEnter();
            if (entered is null)
            {
                return;
            }

            // read anew: the backup before this one may have taken hours, and somebody may have changed the plan meanwhile
            db.ChangeTracker.Clear();
            var plan = await db.BackupPlan.Include(p => p.Target).FirstOrDefaultAsync(p => p.Id == id && p.IsEnabled, ct);
            if (plan is null || plan.NextRunAt > Now)
            {
                continue;
            }

            if (plan.NextRunAt is null)
            {
                await PlanAsync(plan, p => p.NextRunAt = BackupSchedule.Next(p.Timing, now, options.Zone));
                continue;
            }

            await RunPlanAsync(plan, manual: false, ct);
        }

        await db.BackupRun.Where(r => r.StartedAt < now - RunsKept).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Runs that still stand as running although nobody holds the gate: MatBiz ended in the middle, by a stop, a kill or a power failure. They failed, and
    /// the pages say so.
    /// </summary>
    private async Task EndInterruptedAsync(CancellationToken ct)
    {
        if (!await db.BackupRun.AnyAsync(r => r.Status == BackupRunStatus.Running, ct))
        {
            return;
        }

        using var entered = gate.TryEnter();
        if (entered is null)
        {
            return;
        }

        var runs = await db.BackupRun.Where(r => r.Status == BackupRunStatus.Running).ToListAsync(ct);
        foreach (var run in runs)
        {
            (run.Status, run.FinishedAt, run.Message) = (BackupRunStatus.Failed, Now, Text.T("backup.Run.Interrupted"));
        }

        await db.SaveChangesAsync(ct);
        await RefreshTodosAsync();
    }

    /// <summary>
    /// Runs a plan (the caller holds the gate): the file, the target, the rules of retention, the run. A failure is a run too. An upload may take hours, so
    /// how it ended is written whatever happened to the plan meanwhile.
    /// </summary>
    private async Task<BackupRun> RunPlanAsync(BackupPlan plan, bool manual, CancellationToken ct)
    {
        var target = plan.Target ?? await db.BackupTarget.FirstAsync(t => t.Id == plan.TargetId, ct);
        var run = new BackupRun { PlanId = plan.Id, PlanName = plan.Name, TargetName = target.Name, StartedAt = Now, Manual = manual, Status = BackupRunStatus.Running };
        db.BackupRun.Add(run);
        await db.SaveChangesAsync(ct);

        string? file = null;
        try
        {
            var passphrase = secrets.UnprotectPassphrase(plan.PassphraseProtected);
            file = await CreateFileAsync(plan.Scope, passphrase, ct);
            var name = BackupNames.Make(plan.Name, run.StartedAt, !string.IsNullOrEmpty(passphrase), plan.AppId);
            var store = stores.Create(Settings(target));
            await using (var input = File.OpenRead(file))
            {
                run.Size = input.Length;
                await store.WriteAsync(name, input, ct);
            }

            run.FileName = name;
            run.Status = BackupRunStatus.Ok;
            var removed = await ApplyRetentionAsync(plan, target, store, ct);
            run.Message = removed is null ? Text.T("backup.Run.NotCleaned") : removed > 0 ? Text.T("backup.Run.Removed", removed) : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // the application is stopping: a backup that is not whole at the target is no backup; the plan is still due and runs after the start
            run.FinishedAt = Now;
            if (run.Status == BackupRunStatus.Running)
            {
                run.Status = BackupRunStatus.Failed;
                run.Message = Text.T("backup.Run.Interrupted");
                await db.SaveChangesAsync(CancellationToken.None);
            }
            else
            {
                await EndAsync(run, plan);
            }

            throw;
        }
        catch (Exception ex)
        {
            // the messages of the stores and of the database carry no secret (the password goes to SMBLibrary only, MatCloud's words come without its key)
            logger.LogError(ex, "The backup plan {Plan} failed.", plan.Name);
            run.Status = BackupRunStatus.Failed;
            run.Message = Cut(ex is BizException biz ? Text.T(biz.TextKey, [.. biz.Args]) : ex.Message, BackupRun.MessageLength);
        }
        finally
        {
            if (file is not null)
            {
                TryDelete(file);
            }
        }

        await EndAsync(run, plan);

        // the audit log of a company is read by others than administrators: the words of MatCloud stay on the pages of the administrators
        var isCloud = target.Kind == BackupTargetKind.MatCloud;
        await audit.WriteAsync(
            run.Status == BackupRunStatus.Ok ? "backup.created" : "backup.failed",
            null,
            $"{run.PlanName} -> {target.Name}: {run.FileName ?? (isCloud ? Text.In(BizLanguages.Default, "backup.Todo.CloudFailed") : run.Message)}",
            CancellationToken.None);
        if (isCloud)
        {
            await RefreshTodosAsync();
        }

        return run;
    }

    /// <summary>Writes how <paramref name="run"/> ended, alone and first; then when its plan runs next, by the plan as it is now.</summary>
    private async Task EndAsync(BackupRun run, BackupPlan plan)
    {
        var finished = Now;
        run.FinishedAt = finished;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
                break;
            }
            catch (Exception ex) when (attempt < 3)
            {
                // the database was restarted while the upload ran: the first question over an old connection fails
                logger.LogWarning(ex, "The end of the backup plan {Plan} could not be written; once more.", plan.Name);
            }
        }

        await PlanAsync(plan, p =>
        {
            p.FailedAttempts = run.Status == BackupRunStatus.Failed ? p.FailedAttempts + 1 : 0;
            p.NextRunAt = !p.IsEnabled ? null
                : run.Status == BackupRunStatus.Failed && p.FailedAttempts <= 3 ? finished.AddMinutes(15 * p.FailedAttempts)
                : BackupSchedule.Next(p.Timing, finished, options.Zone);
        });
    }

    /// <summary>Changes a plan as it is now; one that is gone stays gone, and one somebody saves at the same moment is read once more.</summary>
    private async Task PlanAsync(BackupPlan plan, Action<BackupPlan> change)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await db.Entry(plan).ReloadAsync(CancellationToken.None);
            if (db.Entry(plan).State == EntityState.Detached)
            {
                return;
            }

            change(plan);
            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
                return;
            }
            catch (BizConflictException)
            {
                // read it again
            }
        }

        logger.LogWarning("The next run of the backup plan {Plan} could not be written, it was changed over and over.", plan.Name);
    }

    /// <summary>The point of "Zu erledigen" opens or closes now, not at the next full hour; the run is what it is without that.</summary>
    private async Task RefreshTodosAsync()
    {
        try
        {
            await todos.RefreshAllAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The points about the backup to MatCloud could not be brought up to date.");
        }
    }

    /// <summary>
    /// Removes what no rule of the plan holds, by the rules as they are now; how many, or null when the target did not say what is there. The new backup is
    /// safe either way. Only backups of this plan count: by its id in the file name, a file from before C-05 by the runs. One that nobody can tell stays.
    /// </summary>
    private async Task<int?> ApplyRetentionAsync(BackupPlan ran, BackupTarget target, IBackupStore store, CancellationToken ct)
    {
        BackupPlan? plan;
        List<BackupFileInfo> mine;
        try
        {
            plan = await db.BackupPlan.AsNoTracking().FirstOrDefaultAsync(p => p.Id == ran.Id && p.TargetId == target.Id, ct);
            if (plan is null)
            {
                // deleted, or moved to another target meanwhile: its rules say nothing about this one any more
                return 0;
            }

            var files = (await store.ListAsync(ct)).Where(f => f.IsOwn).ToList();
            var unnamed = files.Where(f => BackupNames.IsOf(f.Name, plan.AppId) is null).Select(f => f.Name).Distinct().ToList();
            var made = unnamed.Count == 0 ? [] : await db.BackupRun.Where(r => r.PlanId == plan.Id && unnamed.Contains(r.FileName!)).Select(r => r.FileName!).ToListAsync(ct);
            mine = [.. files.Where(f => BackupNames.IsOf(f.Name, plan.AppId) ?? made.Contains(f.Name))];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // also the database: the backup is at the target, whatever goes wrong now
            logger.LogWarning(ex, "The backups of the plan {Plan} could not be listed; nothing is removed.", ran.Name);
            return null;
        }

        // MatCloud keeps the newest ten at the most, so the rules per day, week and month cannot hold there (C-05)
        var delete = target.Kind == BackupTargetKind.MatCloud
            ? BackupRetention.ToDelete(mine, Math.Min(plan.KeepLast, MatCloudBackupStore.MaxKept), 0, 0, 0, options.Zone)
            : BackupRetention.ToDelete(mine, plan.KeepLast, plan.KeepDaily, plan.KeepWeekly, plan.KeepMonthly, options.Zone);
        var removed = 0;
        foreach (var f in delete)
        {
            try
            {
                await store.DeleteAsync(f.Key, ct);
                removed++;
            }
            catch (Exception ex) when (ex is BackupStoreException or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "The old backup {Name} could not be removed.", f.Name);
            }
        }

        return removed;
    }

    /// <summary>Writes a backup to a file in the temporary folder (encrypted when there is a passphrase). The caller deletes the file.</summary>
    private async Task<string> CreateFileAsync(BackupScope scope, string? passphrase, CancellationToken ct)
    {
        // never the staged ones here: a restore makes its safety copy while its own staged file waits
        CleanTemp(WorkKept, WorkPrefix, MatCloudBackupStore.TempPrefix);
        var zipPath = Path.Combine(paths.Temp, WorkPrefix + Guid.NewGuid().ToString("N") + ".zip");
        string? encryptedPath = null;
        try
        {
            await WriteArchiveAsync(zipPath, scope, ct);
            if (string.IsNullOrEmpty(passphrase))
            {
                return zipPath;
            }

            encryptedPath = zipPath + ".enc";
            await using (var input = File.OpenRead(zipPath))
            await using (var output = File.Create(encryptedPath))
            {
                await BackupCrypto.EncryptAsync(input, output, passphrase, ct);
            }

            File.Delete(zipPath);
            return encryptedPath;
        }
        catch
        {
            TryDelete(zipPath);
            if (encryptedPath is not null)
            {
                TryDelete(encryptedPath);
            }

            throw;
        }
    }

    private async Task WriteArchiveAsync(string path, BackupScope scope, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);

        // the database first: K-15 never rewrites a file, so the files copied afterwards cover every row of the export
        var (tables, migrations) = await database.ExportAsync(zip, ct);
        var hasKeys = await AddFolderAsync(zip, paths.Keys, "keys/", null, null, ct) > 0;
        var hasPlatform = await AddFolderAsync(zip, paths.Platform, "platform/", null, null, ct) > 0;
        var files = new List<BackupFileEntryDto>();
        var problems = new List<string>();
        if (scope == BackupScope.DatabaseAndFiles)
        {
            await AddFolderAsync(zip, paths.Files, "files/", files, problems, ct);
        }

        var manifest = new BackupManifestDto(
            FormatVersion, AppName, AppInfo.Version, Now, scope, data.SchemaPrefix ?? string.Empty, migrations, tables, files, hasKeys, hasPlatform, problems);
        var entry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
        await using var writer = entry.Open();
        await JsonSerializer.SerializeAsync(writer, manifest, Json, ct);
    }

    /// <summary>Every file below <paramref name="folder"/> as <paramref name="prefix"/> + its relative path; with <paramref name="entries"/> also its checksum.</summary>
    private async Task<int> AddFolderAsync(ZipArchive zip, string folder, string prefix, List<BackupFileEntryDto>? entries, List<string>? problems, CancellationToken ct)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var count = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (relative.EndsWith(".part", StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                await using var source = File.OpenRead(file);
                var entry = zip.CreateEntry(prefix + relative, CompressionLevel.Optimal);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var target = entry.Open())
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        sha.AppendData(buffer, 0, read);
                        await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    }
                }

                entries?.Add(new BackupFileEntryDto(relative, entry.FullName, Convert.ToHexStringLower(sha.GetHashAndReset()), source.Length));
                count++;
            }
            catch (IOException ex)
            {
                problems?.Add(relative);
                logger.LogWarning(ex, "The file {File} could not be added to the backup.", relative);
            }
        }

        return count;
    }

    // ------------------------------------------------------------------------------------------------------------- choosing a backup

    public async Task<IReadOnlyList<BackupFileDto>> ListFilesAsync(Guid targetId, CancellationToken ct = default)
    {
        RequireAdmin();
        var target = await db.BackupTarget.AsNoTracking().FirstOrDefaultAsync(t => t.AppId == targetId, ct) ?? throw NotFound();
        try
        {
            return Files(await stores.Create(Settings(target)).ListAsync(ct));
        }
        catch (Exception ex) when (ex is BackupStoreException or IOException or UnauthorizedAccessException)
        {
            throw Unreachable(ex);
        }
    }

    public async Task<IReadOnlyList<BackupFileDto>> SafetyCopiesAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        return Files(await new LocalBackupStore(paths.Safety).ListAsync(ct));
    }

    public async Task<StagedBackupDto> StageAsync(Stream file, string? passphrase, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        RequireAdmin();
        return await StageCoreAsync(file, passphrase, ct);
    }

    public async Task<StagedBackupDto> StageFromTargetAsync(Guid targetId, string fileName, string? passphrase, CancellationToken ct = default)
    {
        RequireAdmin();
        var target = await db.BackupTarget.AsNoTracking().FirstOrDefaultAsync(t => t.AppId == targetId, ct) ?? throw NotFound();
        if (!BackupNames.IsBackup(BackupNames.SplitKey(fileName).Name))
        {
            throw Invalid("backup.Error.NotABackupName");
        }

        Stream stream;
        try
        {
            stream = await stores.Create(Settings(target)).OpenReadAsync(fileName, ct);
        }
        catch (Exception ex) when (ex is BackupStoreException or IOException or UnauthorizedAccessException)
        {
            throw Unreachable(ex);
        }

        await using (stream)
        {
            return await StageCoreAsync(stream, passphrase, ct);
        }
    }

    public async Task<StagedBackupDto> StageSafetyCopyAsync(string fileName, CancellationToken ct = default)
    {
        RequireAdmin();
        if (!BackupNames.IsBackup(fileName))
        {
            throw Invalid("backup.Error.NotABackupName");
        }

        Stream stream;
        try
        {
            stream = await new LocalBackupStore(paths.Safety).OpenReadAsync(fileName, ct);
        }
        catch (BackupStoreException ex)
        {
            throw Unreachable(ex);
        }

        await using (stream)
        {
            return await StageCoreAsync(stream, null, ct);
        }
    }

    public async Task<StagedBackupDto?> StagedAsync(string token, CancellationToken ct = default)
    {
        RequireAdmin();
        if (StagedPath(token) is not { } path)
        {
            return null;
        }

        try
        {
            return new StagedBackupDto(token, await ReadManifestAsync(path, ct));
        }
        catch (BizException)
        {
            return null;
        }
    }

    public Task DiscardAsync(string token, CancellationToken ct = default)
    {
        RequireAdmin();
        if (StagedPath(token) is { } path)
        {
            TryDelete(path);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Brings a backup (plain or encrypted) into a plain zip in the temporary folder: decrypted when it is encrypted; then its description is read and
    /// checked. Nothing else changes. Only bytes that cannot be read twice (a share) are kept in a file first: a second copy of a large backup may be more
    /// than the disk has.
    /// </summary>
    private async Task<StagedBackupDto> StageCoreAsync(Stream source, string? passphrase, CancellationToken ct)
    {
        CleanTemp(TimeSpan.FromHours(2), StagedPrefix, RawPrefix);
        var token = Guid.NewGuid().ToString("N");
        var raw = Path.Combine(paths.Temp, RawPrefix + token + ".tmp");
        var plain = Path.Combine(paths.Temp, StagedPrefix + token + ".zip");
        try
        {
            try
            {
                if (source.CanSeek)
                {
                    await PlainAsync(source, plain, passphrase, ct);
                }
                else
                {
                    await using (var output = File.Create(raw))
                    {
                        await source.CopyToAsync(output, ct);
                    }

                    await using var input = File.OpenRead(raw);
                    await PlainAsync(input, plain, passphrase, ct);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "A backup could not be brought into the temporary folder.");
                throw Invalid("backup.Error.NotStaged", ex.Message);
            }

            var manifest = await ReadManifestAsync(plain, ct);
            await RefuseNewerAsync(manifest, ct);
            return new StagedBackupDto(token, manifest);
        }
        catch
        {
            TryDelete(plain);
            throw;
        }
        finally
        {
            TryDelete(raw);
        }
    }

    /// <summary>Writes <paramref name="input"/> to <paramref name="path"/>, decrypted when it is encrypted.</summary>
    private static async Task PlainAsync(Stream input, string path, string? passphrase, CancellationToken ct)
    {
        await using var result = File.Create(path);
        if (!await BackupCrypto.IsEncryptedAsync(input, ct))
        {
            await input.CopyToAsync(result, ct);
            return;
        }

        if (string.IsNullOrEmpty(passphrase))
        {
            throw new BizException(BackupErrors.WrongPassphrase, "backup.Error.PassphraseMissing") { Field = "Passphrase" };
        }

        try
        {
            await BackupCrypto.DecryptAsync(input, result, passphrase, ct);
        }
        catch (BackupPassphraseException)
        {
            throw new BizException(BackupErrors.WrongPassphrase, "backup.Error.WrongPassphrase") { Field = "Passphrase" };
        }
        catch (CryptographicException)
        {
            throw Invalid("backup.Error.Damaged");
        }
    }

    private static async Task<BackupManifestDto> ReadManifestAsync(string zipPath, CancellationToken ct)
    {
        try
        {
            await using var stream = File.OpenRead(zipPath);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            return await ReadManifestAsync(zip, ct);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or NotSupportedException or EndOfStreamException)
        {
            throw Invalid("backup.Error.Damaged");
        }
    }

    private static async Task<BackupManifestDto> ReadManifestAsync(ZipArchive zip, CancellationToken ct)
    {
        var entry = zip.GetEntry("manifest.json") ?? throw Invalid("backup.Error.NoManifest");
        BackupManifestDto? manifest;
        await using (var reader = entry.Open())
        {
            manifest = await JsonSerializer.DeserializeAsync<BackupManifestDto>(reader, Json, ct);
        }

        if (manifest is null || manifest.App != AppName || manifest.Tables is null)
        {
            throw Invalid("backup.Error.NoManifest");
        }

        if (manifest.Format > FormatVersion)
        {
            throw new BizException(BackupErrors.NewerVersion, "backup.Error.NewerVersion", manifest.AppVersion ?? string.Empty);
        }

        if (manifest.Format < FormatVersion)
        {
            throw Invalid("backup.Error.OldFormat");
        }

        return manifest with
        {
            Migrations = manifest.Migrations ?? new Dictionary<string, string>(),
            Files = manifest.Files ?? [],
            Problems = manifest.Problems ?? [],
        };
    }

    /// <summary>A backup whose newest migration of any history is newer than the one here comes from a newer version.</summary>
    private async Task RefuseNewerAsync(BackupManifestDto manifest, CancellationToken ct)
    {
        var here = await database.LatestMigrationsAsync(ct);
        if (manifest.Migrations.Any(m => here.TryGetValue(m.Key, out var mine) && string.CompareOrdinal(m.Value, mine) > 0))
        {
            throw new BizException(BackupErrors.NewerVersion, "backup.Error.NewerVersion", manifest.AppVersion);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- restoring

    public async Task<RestoreResultDto> RestoreAsync(string token, RestoreOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        RequireAdmin();
        var path = StagedPath(token) ?? throw Invalid("backup.Error.StagedGone");
        using var entered = gate.TryEnter() ?? throw Busy();

        var manifest = await ReadManifestAsync(path, ct);
        await RefuseNewerAsync(manifest, ct);
        var safety = await MakeSafetyCopyAsync(ct);
        var running = await db.BackupPlan.AsNoTracking().Where(p => p.IsEnabled).Select(p => p.AppId).ToListAsync(ct);
        var notes = new List<string>();
        DatabaseRestore restored;
        var files = 0;
        await using (var stream = File.OpenRead(path))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            try
            {
                restored = await database.RestoreAsync(zip, manifest.Tables, ct);
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or InvalidDataException)
            {
                logger.LogError(ex, "The restore of the database failed; nothing was changed.");
                throw Invalid("backup.Error.DatabaseFailed", ex.Message);
            }

            notes.AddRange(restored.Notes);

            // the database is replaced: what follows (caches, migrations, plans that must not run here, sessions) is finished, whoever leaves the page
            ct = CancellationToken.None;

            // every cache of the database forgets (settings, the state of the modules, sessions …); then, as at the start, what is missing is
            // migrated and every company's modules are prepared
            foreach (var cache in caches)
            {
                cache.Clear();
            }

            await migrator.MigrateAllAsync(ct);
            await modules.PrepareAsync(ct);

            if (await StopPlansAsync(p => !running.Contains(p.AppId), ct))
            {
                notes.Add(Text.T("backup.Restore.PlansOff"));
            }

            // every session ends: who was signed in before signs in again (also the sessions that came back with the backup)
            await db.AccountSession.ExecuteDeleteAsync(ct);

            // a backup holds its own run as running: it is the one that succeeded, not one that was interrupted
            await db.BackupRun.Where(r => r.Status == BackupRunStatus.Running).ExecuteDeleteAsync(ct);

            if (options.Files)
            {
                if (manifest.Scope == BackupScope.Database)
                {
                    notes.Add(Text.T("backup.Restore.NoFiles"));
                }
                else
                {
                    files = await RestoreFilesAsync(zip, manifest, notes, ct);
                }
            }

            if (options.Settings && (manifest.HasKeys || manifest.HasPlatform))
            {
                var (any, cloud) = await RestoreSettingsAsync(zip, ct);
                if (any)
                {
                    notes.Add(Text.T("backup.Restore.Restart"));
                }

                if (cloud == CloudConnection.Kept)
                {
                    notes.Add(Text.T("backup.Restore.CloudKept"));
                }
                else if (cloud == CloudConnection.CameBack && await StopCloudPlansAsync(ct))
                {
                    notes.Add(Text.T("backup.Restore.CloudPlansOff"));
                }
            }
        }

        // the staged file is closed now: it goes, so the confirmation cannot be sent twice
        TryDelete(path);
        await audit.WriteAsync("backup.restored", null, $"{manifest.CreatedUtc:yyyy-MM-dd HH:mm} UTC, {manifest.AppVersion}", ct);
        return new RestoreResultDto(restored.Tables, restored.Rows, files, safety, notes);
    }

    /// <summary>Adds the files of the backup that are missing here; a file that is there stays (K-15 never rewrites one). What is missing in the archive goes to the notes.</summary>
    private async Task<int> RestoreFilesAsync(ZipArchive zip, BackupManifestDto manifest, List<string> notes, CancellationToken ct)
    {
        var count = 0;
        foreach (var f in manifest.Files)
        {
            var target = Path.GetFullPath(Path.Combine(paths.Files, f.Key));
            if (!BackupPaths.IsInside(target, paths.Files) || !f.Entry.StartsWith("files/", StringComparison.Ordinal))
            {
                notes.Add(Text.T("backup.Restore.FileOutside", f.Key));
                continue;
            }

            if (File.Exists(target))
            {
                continue;
            }

            if (zip.GetEntry(f.Entry) is not { } entry)
            {
                notes.Add(Text.T("backup.Restore.FileMissing", f.Key));
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var part = target + ".part";
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = entry.Open())
            await using (var output = File.Create(part))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    sha.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }

            if (!string.Equals(Convert.ToHexStringLower(sha.GetHashAndReset()), f.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(part);
                notes.Add(Text.T("backup.Restore.FileDamaged", f.Key));
                continue;
            }

            File.Move(part, target);
            count++;
        }

        if (manifest.Problems.Count > 0)
        {
            notes.Add(Text.T("backup.Restore.Problems", manifest.Problems.Count, manifest.Problems[0]));
        }

        return count;
    }

    /// <summary>What a restore did with the connection to MatCloud (C-05).</summary>
    private enum CloudConnection
    {
        /// <summary>There was none in the backup.</summary>
        None,

        /// <summary>This installation has its own, which stays: the one of the backup belongs to the server that made it.</summary>
        Kept,

        /// <summary>It came back with the backup: from now on this installation is the same device in MatCloud as the one that made the backup.</summary>
        CameBack,
    }

    /// <summary>
    /// The plans to MatCloud of a restored installation that took the connection over from the backup stay off until an administrator switches them on: if the
    /// other server still runs, both would push out each other's backups (MatCloud keeps the newest ten of a device).
    /// </summary>
    private Task<bool> StopCloudPlansAsync(CancellationToken ct) => StopPlansAsync(p => p.Target!.Kind == BackupTargetKind.MatCloud, ct);

    /// <summary>
    /// Switches plans off after a restore, until an administrator switches them on. A plan that did not run here before belongs to the server that made the
    /// backup: if that one still runs, both would write to the same folder, share or account as the same plan and remove each other's backups.
    /// </summary>
    /// <returns>Whether one was on.</returns>
    private async Task<bool> StopPlansAsync(Expression<Func<BackupPlan, bool>> which, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var plans = await db.BackupPlan.Where(p => p.IsEnabled).Where(which).ToListAsync(ct);
        foreach (var plan in plans)
        {
            plan.IsEnabled = false;
            plan.NextRunAt = null;
        }

        await db.SaveChangesAsync(ct);
        return plans.Count > 0;
    }

    /// <summary>
    /// The keys of the key ring that are not here yet are added (the ones here stay); the platform's connection data come back as they were, but for a
    /// connection to MatCloud this installation has itself.
    /// </summary>
    private async Task<(bool Any, CloudConnection Cloud)> RestoreSettingsAsync(ZipArchive zip, CancellationToken ct)
    {
        var any = false;
        var cloud = CloudConnection.None;
        foreach (var entry in zip.Entries.Where(e => e.Name.Length > 0))
        {
            string root;
            string relative;
            bool overwrite;
            if (entry.FullName.StartsWith("keys/", StringComparison.Ordinal))
            {
                (root, relative, overwrite) = (paths.Keys, entry.FullName["keys/".Length..], false);
            }
            else if (entry.FullName.StartsWith("platform/", StringComparison.Ordinal))
            {
                (root, relative, overwrite) = (paths.Platform, entry.FullName["platform/".Length..], true);
            }
            else
            {
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(root, relative));
            if (!BackupPaths.IsInside(target, root) || (!overwrite && File.Exists(target)))
            {
                continue;
            }

            if (root == paths.Platform && string.Equals(relative, MatCloudConnection.FileName, StringComparison.OrdinalIgnoreCase))
            {
                cloud = File.Exists(target) ? CloudConnection.Kept : CloudConnection.CameBack;
                if (cloud == CloudConnection.Kept)
                {
                    continue;
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using (var source = entry.Open())
            await using (var output = File.Create(target))
            {
                await source.CopyToAsync(output, ct);
            }

            any = true;
        }

        return (any, cloud);
    }

    /// <summary>Before a restore the current state (database, keys, platform) is saved into <c>{data}/backups/safety</c>, so that a wrong restore can be taken back; the newest three are kept.</summary>
    private async Task<string> MakeSafetyCopyAsync(CancellationToken ct)
    {
        try
        {
            var file = await CreateFileAsync(BackupScope.Database, null, ct);
            Directory.CreateDirectory(paths.Safety);
            var name = BackupNames.Make("safety", Now, false);
            File.Move(file, Path.Combine(paths.Safety, name), overwrite: true);
            foreach (var old in new DirectoryInfo(paths.Safety).GetFiles().Where(f => BackupNames.IsBackup(f.Name)).OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(SafetyCopiesKept))
            {
                old.Delete();
            }

            return name;
        }
        catch (Exception ex) when (ex is IOException or NpgsqlException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "No safety copy before the restore.");
            throw new BizException(BackupErrors.Invalid, "backup.Error.NoSafetyCopy", ex.Message);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private string? StagedPath(string? token)
    {
        if (token is null || token.Length != 32 || !Guid.TryParseExact(token, "N", out _))
        {
            return null;
        }

        var path = Path.Combine(paths.Temp, StagedPrefix + token + ".zip");
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Removes temporary files that are older than <paramref name="kept"/>: staged and raw ones nobody went on with, or what a process left that ended in
    /// the middle of a run, a download or a question to MatCloud.
    /// </summary>
    private void CleanTemp(TimeSpan kept, params string[] prefixes)
    {
        var before = Now - kept;
        foreach (var f in new DirectoryInfo(paths.Temp).GetFiles().Where(f => prefixes.Any(p => f.Name.StartsWith(p, StringComparison.Ordinal)) && f.LastWriteTimeUtc < before))
        {
            TryDelete(f.FullName);
        }
    }

    internal BackupTargetSettings Settings(BackupTarget target) =>
        new(target.Name, target.Kind, target.Path, target.Host, target.Port, target.Share, target.Domain, target.UserName, secrets.UnprotectPassword(target.PasswordProtected));

    private static IReadOnlyList<BackupFileDto> Files(IEnumerable<BackupFileInfo> files) =>
        [.. files.OrderByDescending(f => f.CreatedUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal).Select(f => new BackupFileDto(f.Name, f.CreatedUtc, f.Size, BackupNames.IsEncrypted(f.Name)) { Key = f.Key, Device = f.Device })];

    private async Task<Dictionary<long, Guid>> PlanIdsAsync(IEnumerable<BackupRun> runs, CancellationToken ct)
    {
        var ids = runs.Where(r => r.PlanId is not null).Select(r => r.PlanId!.Value).Distinct().ToList();
        return ids.Count == 0 ? [] : await db.BackupPlan.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.AppId, ct);
    }

    private async Task<BackupRunDto> DtoAsync(BackupRun run, CancellationToken ct) => Dto(run, await PlanIdsAsync([run], ct));

    private static BackupRunDto Dto(BackupRun r, Dictionary<long, Guid> plans) =>
        new(r.AppId, r.PlanId is { } p && plans.TryGetValue(p, out var id) ? id : null, r.PlanName, r.TargetName, r.FileName, r.Size, r.Status, r.Message, r.StartedAt, r.FinishedAt, r.Manual);

    private void RequireAdmin()
    {
        if (!host.Actor.IsAdmin)
        {
            throw new BizException("forbidden", "backup.Error.Forbidden");
        }
    }

    internal static BizException NotFound() => new("not_found", "backup.Error.NotFound");

    internal static BizException Busy() => new(BackupErrors.Busy, "backup.Error.Busy");

    internal static BizException Invalid(string key, params object[] args) => new(BackupErrors.Invalid, key, args);

    internal static BizException Unreachable(Exception ex) => new(BackupErrors.TargetUnreachable, "backup.Error.TargetUnreachable", ex.Message);

    private static string? Cut(string? value, int max) => value is null || value.Length <= max ? value : value[..max];

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temporary file that stays is removed with the next clean-up
        }
    }
}
