using System.IO.Compression;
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
        var run = await RunPlanAsync(plan, manual: true, ct);
        return await DtoAsync(run, ct);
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

        var now = Now;
        var plans = await db.BackupPlan.Include(p => p.Target).Where(p => p.IsEnabled).OrderBy(p => p.Id).ToListAsync(ct);
        foreach (var plan in plans)
        {
            if (plan.NextRunAt is null)
            {
                plan.NextRunAt = BackupSchedule.Next(plan.Timing, now, options.Zone);
                await db.SaveChangesAsync(ct);
                continue;
            }

            if (plan.NextRunAt > now)
            {
                continue;
            }

            using var entered = gate.TryEnter();
            if (entered is null)
            {
                return;
            }

            await RunPlanAsync(plan, manual: false, ct);
        }

        await db.BackupRun.Where(r => r.StartedAt < now - RunsKept).ExecuteDeleteAsync(ct);
    }

    /// <summary>Runs a plan (the caller holds the gate): the file, the target, the rules of retention, the run. A failure is a run too.</summary>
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
            var name = BackupNames.Make(plan.Name, run.StartedAt, !string.IsNullOrEmpty(passphrase));
            var store = stores.Create(Settings(target));
            await using (var input = File.OpenRead(file))
            {
                run.Size = input.Length;
                await store.WriteAsync(name, input, ct);
            }

            run.FileName = name;
            var removed = await ApplyRetentionAsync(plan, store, ct);
            run.Status = BackupRunStatus.Ok;
            run.Message = removed > 0 ? Text.T("backup.Run.Removed", removed) : null;
            plan.FailedAttempts = 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // the messages of the stores and of the database carry no secret (the password goes to SMBLibrary only)
            logger.LogError(ex, "The backup plan {Plan} failed.", plan.Name);
            run.Status = BackupRunStatus.Failed;
            run.Message = Cut(ex is BizException biz ? Text.T(biz.TextKey, [.. biz.Args]) : ex.Message, BackupRun.MessageLength);
            plan.FailedAttempts++;
        }
        finally
        {
            if (file is not null)
            {
                TryDelete(file);
            }
        }

        run.FinishedAt = Now;
        plan.NextRunAt = run.Status == BackupRunStatus.Failed && plan.FailedAttempts <= 3
            ? run.FinishedAt.Value.AddMinutes(15 * plan.FailedAttempts)
            : BackupSchedule.Next(plan.Timing, run.FinishedAt.Value, options.Zone);
        await db.SaveChangesAsync(CancellationToken.None);
        await audit.WriteAsync(
            run.Status == BackupRunStatus.Ok ? "backup.created" : "backup.failed",
            null,
            $"{plan.Name} -> {target.Name}: {run.FileName ?? run.Message}",
            CancellationToken.None);
        return run;
    }

    private async Task<int> ApplyRetentionAsync(BackupPlan plan, IBackupStore store, CancellationToken ct)
    {
        var label = BackupNames.LabelOf(BackupNames.Make(plan.Name, Now, false));
        var mine = (await store.ListAsync(ct)).Where(f => BackupNames.LabelOf(f.Name) == label).ToList();
        var delete = BackupRetention.ToDelete(mine, plan.KeepLast, plan.KeepDaily, plan.KeepWeekly, plan.KeepMonthly, options.Zone);
        var removed = 0;
        foreach (var f in delete)
        {
            try
            {
                await store.DeleteAsync(f.Name, ct);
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
        if (!BackupNames.IsBackup(fileName))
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
    /// Brings a backup (plain or encrypted) into a plain zip in the temporary folder: first the bytes as they came (a share cannot be read twice),
    /// then decrypted when they are encrypted; then its description is read and checked. Nothing else changes.
    /// </summary>
    private async Task<StagedBackupDto> StageCoreAsync(Stream source, string? passphrase, CancellationToken ct)
    {
        CleanStaged();
        var token = Guid.NewGuid().ToString("N");
        var raw = Path.Combine(paths.Temp, RawPrefix + token + ".tmp");
        var plain = Path.Combine(paths.Temp, StagedPrefix + token + ".zip");
        try
        {
            await using (var output = File.Create(raw))
            {
                await source.CopyToAsync(output, ct);
            }

            await using (var input = File.OpenRead(raw))
            await using (var result = File.Create(plain))
            {
                if (await BackupCrypto.IsEncryptedAsync(input, ct))
                {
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
                else
                {
                    await input.CopyToAsync(result, ct);
                }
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

            // every cache of the database forgets (settings, the state of the modules, sessions …); then, as at the start, what is missing is
            // migrated and every company's modules are prepared
            foreach (var cache in caches)
            {
                cache.Clear();
            }

            await migrator.MigrateAllAsync(ct);
            await modules.PrepareAsync(ct);

            // every session ends: who was signed in before signs in again (also the sessions that came back with the backup)
            await db.AccountSession.ExecuteDeleteAsync(ct);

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

            if (options.Settings && (manifest.HasKeys || manifest.HasPlatform) && await RestoreSettingsAsync(zip, ct))
            {
                notes.Add(Text.T("backup.Restore.Restart"));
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

    /// <summary>The keys of the key ring that are not here yet are added (the ones here stay); the platform's connection data come back as they were.</summary>
    private async Task<bool> RestoreSettingsAsync(ZipArchive zip, CancellationToken ct)
    {
        var any = false;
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

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using (var source = entry.Open())
            await using (var output = File.Create(target))
            {
                await source.CopyToAsync(output, ct);
            }

            any = true;
        }

        return any;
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

    /// <summary>Removes staged and raw files nobody went on with (older than two hours).</summary>
    private void CleanStaged()
    {
        var before = Now.AddHours(-2);
        foreach (var f in new DirectoryInfo(paths.Temp).GetFiles().Where(f => (f.Name.StartsWith(StagedPrefix, StringComparison.Ordinal) || f.Name.StartsWith(RawPrefix, StringComparison.Ordinal)) && f.LastWriteTimeUtc < before))
        {
            TryDelete(f.FullName);
        }
    }

    internal BackupTargetSettings Settings(BackupTarget target) =>
        new(target.Name, target.Kind, target.Path, target.Host, target.Port, target.Share, target.Domain, target.UserName, secrets.UnprotectPassword(target.PasswordProtected));

    private static IReadOnlyList<BackupFileDto> Files(IEnumerable<BackupFileInfo> files) =>
        [.. files.OrderByDescending(f => f.CreatedUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal).Select(f => new BackupFileDto(f.Name, f.CreatedUtc, f.Size, BackupNames.IsEncrypted(f.Name)))];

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
