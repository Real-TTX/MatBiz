namespace MatBiz.Kernel.Hosting;

/// <summary>
/// What the host knows about the installation it runs (S-03: the procedure documentation names it): its version and how it is backed up. It names no path, no address and no secret. A host that does not
/// say it (MatCloud backs up by itself) leaves it at <see cref="UnknownInstallation"/>, and the documentation asks the company for it.
/// </summary>
public interface IInstallation
{
    /// <summary>The version of MatBiz; null when nobody says it.</summary>
    string? Version { get; }

    /// <summary>The plans of the backup; null when nobody knows them, empty when there is none.</summary>
    Task<IReadOnlyList<InstallationBackup>?> BackupsAsync(CancellationToken ct = default);
}

/// <summary>A plan of the backup.</summary>
/// <param name="Name">Its name.</param>
/// <param name="TargetName">The name of its target.</param>
/// <param name="IsEnabled">Whether it runs.</param>
/// <param name="WithFiles">Whether the stored files are in it, not only the database.</param>
/// <param name="Encrypted">Whether it is encrypted.</param>
/// <param name="NextRunAt">When it runs next (UTC).</param>
public sealed record InstallationBackup(string Name, string TargetName, bool IsEnabled, bool WithFiles, bool Encrypted, DateTime? NextRunAt);

/// <summary><see cref="IInstallation"/> of a host that says nothing.</summary>
public sealed class UnknownInstallation : IInstallation
{
    public string? Version => null;

    public Task<IReadOnlyList<InstallationBackup>?> BackupsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<InstallationBackup>?>(null);
}
