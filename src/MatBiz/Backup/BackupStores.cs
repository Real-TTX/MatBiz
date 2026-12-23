using MatBiz.Contracts.Backup;
using MatBiz.Kernel.Texts;

namespace MatBiz.Host.Backup;

/// <summary>A target cannot be reached, read or written; the message says what is wrong in words (the language of the current flow).</summary>
public sealed class BackupStoreException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// A place backups are written to (extension point of K-19): a folder, a folder on a share of a NAS, MatCloud (C-05). A store knows the
/// names of backups (<see cref="BackupNames"/>), nothing else. Failures are <see cref="BackupStoreException"/> or <see cref="IOException"/>.
/// </summary>
public interface IBackupStore
{
    /// <summary>The backups at the target.</summary>
    Task<IReadOnlyList<BackupFileInfo>> ListAsync(CancellationToken ct = default);

    /// <summary>Writes <paramref name="content"/> as <paramref name="name"/>; a file that is not whole never carries the name.</summary>
    Task WriteAsync(string name, Stream content, CancellationToken ct = default);

    /// <summary>The content of <paramref name="name"/> (<see cref="BackupFileInfo.Key"/>), to be disposed by the caller.</summary>
    Task<Stream> OpenReadAsync(string name, CancellationToken ct = default);

    /// <summary>Deletes <paramref name="name"/> (<see cref="BackupFileInfo.Key"/>).</summary>
    Task DeleteAsync(string name, CancellationToken ct = default);

    /// <summary>Tries the target: is it there, can a file be written? The message says what was found or what is wrong, in words.</summary>
    Task<BackupCheckDto> CheckAsync(CancellationToken ct = default);
}

/// <summary>What a store needs of a target: its values, the password in the clear (unprotected by the caller).</summary>
/// <param name="Name">The name of the target.</param>
/// <param name="Kind">The kind.</param>
/// <param name="Path">The folder (a folder of the server; the folder inside a share).</param>
/// <param name="Host">The server.</param>
/// <param name="Port">The port.</param>
/// <param name="Share">The share.</param>
/// <param name="Domain">The domain.</param>
/// <param name="UserName">The user.</param>
/// <param name="Password">The password.</param>
public sealed record BackupTargetSettings(
    string Name,
    BackupTargetKind Kind,
    string Path,
    string? Host,
    int Port,
    string? Share,
    string? Domain,
    string? UserName,
    string? Password);

/// <summary>
/// A further kind of target (extension point of K-19): registered as a singleton or scoped <see cref="IBackupStoreProvider"/>, it makes the stores
/// of <see cref="Kind"/>; so MatCloud comes in with C-05 without a change to the stores here. The pages offer its kind once it is registered.
/// </summary>
public interface IBackupStoreProvider
{
    /// <summary>The kind it serves.</summary>
    BackupTargetKind Kind { get; }

    /// <summary>Whether a target of the kind can be made right now (MatCloud: while the installation is connected). One that is there stays.</summary>
    bool IsAvailable => true;

    /// <summary>The store of <paramref name="target"/>.</summary>
    IBackupStore Create(BackupTargetSettings target);
}

/// <summary>A folder of the server: outside the data folder, or <c>{data}/backups</c>.</summary>
public sealed class LocalBackupStore(string folder) : IBackupStore
{
    /// <summary>The full path of the folder.</summary>
    public string Folder { get; } = System.IO.Path.GetFullPath(folder);

    public Task<IReadOnlyList<BackupFileInfo>> ListAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(Folder))
        {
            return Task.FromResult<IReadOnlyList<BackupFileInfo>>([]);
        }

        IReadOnlyList<BackupFileInfo> list = [.. new DirectoryInfo(Folder).EnumerateFiles().Where(f => BackupNames.IsBackup(f.Name))
            .Select(f => new BackupFileInfo(f.Name, f.LastWriteTimeUtc, f.Length))];
        return Task.FromResult(list);
    }

    public async Task WriteAsync(string name, Stream content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        Directory.CreateDirectory(Folder);
        var path = PathOf(name);
        var partial = path + ".partial";
        try
        {
            await using (var file = File.Create(partial))
            {
                await content.CopyToAsync(file, ct);
            }

            File.Move(partial, path, overwrite: true);
        }
        catch
        {
            File.Delete(partial);
            throw;
        }
    }

    public Task<Stream> OpenReadAsync(string name, CancellationToken ct = default)
    {
        var path = PathOf(name);
        return File.Exists(path)
            ? Task.FromResult<Stream>(File.OpenRead(path))
            : throw new BackupStoreException(Text.T("backup.Local.NotThere", name));
    }

    public Task DeleteAsync(string name, CancellationToken ct = default)
    {
        File.Delete(PathOf(name));
        return Task.CompletedTask;
    }

    public async Task<BackupCheckDto> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var probe = System.IO.Path.Combine(Folder, ".mb-probe-" + Guid.NewGuid().ToString("N")[..8]);
            await File.WriteAllTextAsync(probe, "probe", ct);
            File.Delete(probe);
            var free = new DriveInfo(Folder).AvailableFreeSpace;
            return new BackupCheckDto(true, Text.T("backup.Local.Ok", Folder, BackupFormat.Size(free)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new BackupCheckDto(false, Text.T("backup.Local.Failed", Folder, ex.Message));
        }
    }

    private string PathOf(string name) =>
        BackupNames.IsBackup(name) ? System.IO.Path.Combine(Folder, name) : throw new BackupStoreException(Text.T("backup.Error.NotABackupName"));
}

/// <summary>A folder on a share of a NAS (<see cref="SmbShare"/>).</summary>
public sealed class SmbBackupStore(SmbShare share) : IBackupStore
{
    public async Task<IReadOnlyList<BackupFileInfo>> ListAsync(CancellationToken ct = default) =>
        [.. (await share.ListAsync(ct)).Where(f => BackupNames.IsBackup(f.Name)).Select(f => new BackupFileInfo(f.Name, f.ModifiedUtc, f.Size))];

    public Task WriteAsync(string name, Stream content, CancellationToken ct = default) => share.WriteAsync(Checked(name), content, ct);

    public Task<Stream> OpenReadAsync(string name, CancellationToken ct = default) => share.OpenReadAsync(Checked(name), ct);

    public Task DeleteAsync(string name, CancellationToken ct = default) => share.DeleteAsync(Checked(name), ct);

    public async Task<BackupCheckDto> CheckAsync(CancellationToken ct = default)
    {
        var check = await share.CheckAsync(ct);
        return new BackupCheckDto(check.Ok, check.Ok && check.FreeBytes is { } free ? Text.T("backup.Smb.Free", check.Message, BackupFormat.Size(free)) : check.Message);
    }

    private static string Checked(string name) =>
        BackupNames.IsBackup(name) ? name : throw new BackupStoreException(Text.T("backup.Error.NotABackupName"));
}

/// <summary>Sizes for the messages of the stores.</summary>
internal static class BackupFormat
{
    /// <summary>1.4 GB, 512 MB … (invariant digits; the unit is the same in both languages).</summary>
    public static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value.ToString(unit == 0 ? "0" : "0.#", System.Globalization.CultureInfo.GetCultureInfo(BizLanguages.Current)) + " " + units[unit];
    }
}

/// <summary>
/// Makes the store of a target: a folder and a NAS itself, every other kind through its <see cref="IBackupStoreProvider"/>. A relative folder
/// lies below <c>{data}/backups</c>; a folder in the data folder elsewhere is refused (it would back up into itself).
/// </summary>
public sealed class BackupStoreFactory(BackupPaths paths, IEnumerable<IBackupStoreProvider> providers)
{
    private readonly IReadOnlyList<IBackupStoreProvider> _providers = [.. providers];

    /// <summary>The kinds a target can have here: a folder, a NAS and the kinds of the registered providers.</summary>
    public IReadOnlyList<BackupTargetKind> Kinds =>
        [.. new[] { BackupTargetKind.Smb, BackupTargetKind.Local }.Concat(_providers.Select(p => p.Kind)).Distinct()];

    public IBackupStore Create(BackupTargetSettings target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Kind switch
        {
            BackupTargetKind.Local => new LocalBackupStore(paths.LocalFolder(target.Path)),
            BackupTargetKind.Smb => new SmbBackupStore(new SmbShare(new SmbOptions(target.Host ?? string.Empty, target.Share ?? string.Empty, target.Path, target.Domain, target.UserName, target.Password, target.Port))),
            _ => _providers.LastOrDefault(p => p.Kind == target.Kind)?.Create(target)
                 ?? throw new BackupStoreException(Text.T("backup.Error.NoStore", Text.T("backup.Kind." + target.Kind))),
        };
    }
}

/// <summary>The folders of the backup in the data folder.</summary>
public sealed class BackupPaths(string dataDirectory, string? tempDirectory = null)
{
    /// <summary>The data folder.</summary>
    public string Data { get; } = Path.GetFullPath(dataDirectory);

    /// <summary><c>{data}/backups</c>: the home of local backups.</summary>
    public string Backups => Path.Combine(Data, "backups");

    /// <summary><c>{data}/backups/safety</c>: the safety copies made before a restore.</summary>
    public string Safety => Path.Combine(Backups, "safety");

    /// <summary><c>{data}/files</c> (K-15).</summary>
    public string Files => Path.Combine(Data, "files");

    /// <summary><c>{data}/keys</c>: the key ring of data protection.</summary>
    public string Keys => Path.Combine(Data, "keys");

    /// <summary><c>{data}/matplatform</c>: the platform's connection data.</summary>
    public string Platform => Path.Combine(Data, "matplatform");

    /// <summary>The temporary folder (<c>Backup:TempDirectory</c>, else <c>{data}/tmp</c>); made when it is missing.</summary>
    public string Temp
    {
        get
        {
            var dir = string.IsNullOrWhiteSpace(tempDirectory) ? Path.Combine(Data, "tmp") : Path.GetFullPath(tempDirectory);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>The folder of a local target: empty is <see cref="Backups"/>, relative lies below it, absolute stays as it is.</summary>
    public string LocalFolder(string? path) =>
        string.IsNullOrWhiteSpace(path) ? Backups : Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(Backups, path));

    /// <summary>Whether a local target may write to <paramref name="path"/>: outside the data folder, or inside <see cref="Backups"/> but not in <see cref="Safety"/>.</summary>
    public bool IsAllowedLocal(string? path)
    {
        string folder;
        try
        {
            folder = LocalFolder(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return (!IsInside(folder, Data) || IsInside(folder, Backups) || Same(folder, Backups)) && !IsInside(folder, Safety) && !Same(folder, Safety);
    }

    /// <summary>Whether <paramref name="path"/> lies inside <paramref name="root"/> (not the root itself).</summary>
    public static bool IsInside(string path, string root)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var top = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(top, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static bool Same(string a, string b) =>
        string.Equals(
            Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
