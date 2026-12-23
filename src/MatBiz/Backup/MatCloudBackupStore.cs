using System.Security.Cryptography;
using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Connections;
using MatBiz.Host.Connections;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Texts;

namespace MatBiz.Host.Backup;

/// <summary>
/// The storage of MatCloud as a target (C-05), through <see cref="ICloudAccount"/>: only encrypted backups leave the server, only backups of this
/// installation are deleted, those of others (a new server fetches the old one's) can be read. Several installations write to one place, so a backup is
/// named by its key: the name and the id MatCloud gave it (<see cref="BackupNames.KeyOf"/>).
/// </summary>
internal sealed class MatCloudBackupStore(ICloudAccount cloud, BackupPaths paths) : IBackupStore
{
    /// <summary>
    /// How many backups MatCloud may keep at the most, and what every upload asks for: it counts all backups of the installation together, so a plan that
    /// keeps two would push out the backups of the others. What a plan keeps of its own, the rules of retention remove afterwards.
    /// </summary>
    public const int MaxKept = 10;

    /// <summary>The largest backup MatCloud takes (2 GB).</summary>
    public const long MaxBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>How the file of a download begins, in the temporary folder.</summary>
    public const string TempPrefix = "mb-cloud-";

    public async Task<IReadOnlyList<BackupFileInfo>> ListAsync(CancellationToken ct = default) =>
        [.. (await InWordsAsync(() => cloud.ListBackupsAsync(ct))).Backups.Where(b => BackupNames.IsBackup(b.Name))
            .Select(b => new BackupFileInfo(b.Name, b.CreatedAt.UtcDateTime, b.Size) { Id = b.Id, Device = b.DeviceName, IsOwn = b.OwnDevice })];

    public async Task WriteAsync(string name, Stream content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!BackupNames.IsBackup(name) || !BackupNames.IsEncrypted(name) || !await BackupCrypto.IsEncryptedAsync(content, ct))
        {
            throw new BackupStoreException(Text.T("backup.Error.CloudNeedsPassword"));
        }

        if (content.Length > MaxBytes)
        {
            throw new BackupStoreException(Text.T("backup.Cloud.TooLarge", BackupFormat.Size(content.Length), BackupFormat.Size(MaxBytes)));
        }

        // asked before the bytes go out: MatCloud answers a refused upload before it has read them, and that answer may get lost on the way
        var size = content.Length;
        RefuseWhenFull(await InWordsAsync(() => cloud.ListBackupsAsync(ct)), size);

        content.Position = 0;
        var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(content, ct));
        content.Position = 0;
        var stored = await InWordsAsync(async () =>
        {
            try
            {
                return await cloud.UploadBackupAsync(name, content, MaxKept, encrypted: true, ct);
            }
            catch (BizException ex) when (ex.Code == CloudErrors.Unreachable)
            {
                if (await StorageAsync(ct) is { } now)
                {
                    // it arrived and only the answer got lost: size and checksum below say whether it is whole
                    if (now.Backups.FirstOrDefault(b => b.OwnDevice && b.Name == name) is { } arrived)
                    {
                        return arrived;
                    }

                    // something else may have filled the storage meanwhile
                    RefuseWhenFull(now, size);
                }

                throw;
            }
        });
        if (stored.Size != size || !string.Equals(stored.Sha256, sha, StringComparison.OrdinalIgnoreCase))
        {
            throw new BackupStoreException(Text.T("backup.Cloud.Differs"));
        }
    }

    public async Task<Stream> OpenReadAsync(string name, CancellationToken ct = default)
    {
        var file = await FindAsync(name, ct);
        var temp = new FileStream(
            Path.Combine(paths.Temp, TempPrefix + Guid.NewGuid().ToString("N") + ".tmp"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        try
        {
            await InWordsAsync(async () =>
            {
                await cloud.DownloadBackupAsync(file.Id, temp, ct);
                return true;
            });
            await temp.FlushAsync(ct);
            temp.Position = 0;
            if (temp.Length != file.Size || !string.Equals(Convert.ToHexStringLower(await SHA256.HashDataAsync(temp, ct)), file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new BackupStoreException(Text.T("backup.Cloud.Differs"));
            }

            temp.Position = 0;
            return temp;
        }
        catch
        {
            await temp.DisposeAsync();
            throw;
        }
    }

    public async Task DeleteAsync(string name, CancellationToken ct = default)
    {
        // asked anew: MatCloud would delete any backup of the account, so it has to say itself that this one is ours
        var file = await FindAsync(name, ct);
        if (!file.OwnDevice)
        {
            throw new BackupStoreException(Text.T("backup.Cloud.NotOwn", file.DeviceName));
        }

        await InWordsAsync(async () =>
        {
            await cloud.DeleteBackupAsync(file.Id, ct);
            return true;
        });
    }

    public async Task<BackupCheckDto> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            var storage = await cloud.ListBackupsAsync(ct);
            var status = await cloud.StatusAsync(ct);
            var where = CloudAddress.Host(status.Server ?? MatPlatform.MatCloudOptions.DefaultServer);
            var who = status.DisplayName ?? status.Account ?? where;
            return new BackupCheckDto(true, storage.FreeBytes is { } free
                ? Text.T("backup.Cloud.Ok", who, where, BackupFormat.Size(free))
                : Text.T("backup.Cloud.OkNoLimit", who, where));
        }
        catch (BizException ex) when (ex.Code != "forbidden")
        {
            return new BackupCheckDto(false, Text.T(ex.TextKey, [.. ex.Args]));
        }
    }

    /// <summary>
    /// A full storage in words, by the same sum as MatCloud: what is free plus the backups of this installation the upload would push out. MatCloud decides
    /// itself when both numbers were right a moment ago.
    /// </summary>
    private static void RefuseWhenFull(CloudStorageDto storage, long size)
    {
        if (storage.QuotaBytes is not { } quota)
        {
            return;
        }

        var leaving = storage.Backups.Where(b => b.OwnDevice).OrderByDescending(b => b.CreatedAt).Skip(MaxKept - 1).Sum(b => b.Size);
        var free = Math.Max(0, quota - storage.UsedBytes + leaving);
        if (free == 0 || size > free)
        {
            throw new BackupStoreException(Text.T("backup.Cloud.Full", BackupFormat.Size(size), BackupFormat.Size(free)));
        }
    }

    /// <summary>The storage, or null when MatCloud does not say.</summary>
    private async Task<CloudStorageDto?> StorageAsync(CancellationToken ct)
    {
        try
        {
            return await cloud.ListBackupsAsync(ct);
        }
        catch (BizException)
        {
            return null;
        }
    }

    private async Task<CloudBackupDto> FindAsync(string key, CancellationToken ct)
    {
        var (name, id) = BackupNames.SplitKey(key);
        return (await InWordsAsync(() => cloud.ListBackupsAsync(ct))).Backups.FirstOrDefault(b => b.Id == id && b.Name == name && BackupNames.IsBackup(name))
               ?? throw new BackupStoreException(Text.T("backup.Cloud.NotThere", name));
    }

    /// <summary>A problem of the account in words, as the runs and pages of the backup show it.</summary>
    private static async Task<T> InWordsAsync<T>(Func<Task<T>> ask)
    {
        try
        {
            return await ask();
        }
        catch (BizException ex) when (ex.Code != "forbidden")
        {
            throw new BackupStoreException(Text.T(ex.TextKey, [.. ex.Args]));
        }
    }
}

/// <summary>The kind MatCloud of the targets (C-05): offered while the installation is connected.</summary>
internal sealed class MatCloudBackupStoreProvider(ICloudAccount cloud, BackupPaths paths) : IBackupStoreProvider
{
    public BackupTargetKind Kind => BackupTargetKind.MatCloud;

    public bool IsAvailable => cloud.IsConnected;

    public IBackupStore Create(BackupTargetSettings target) => new MatCloudBackupStore(cloud, paths);
}
