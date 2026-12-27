using MatBiz.Contracts.Backup;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Host.Backup;

/// <summary><see cref="IInstallation"/> of the standalone MatBiz: its version and the plans of its backup (K-19). The plans are read by MatBiz itself: a name and a target are no secret of the administrator.</summary>
internal sealed class HostInstallation(IBizHost host, IBackupPlans plans) : IInstallation
{
    public string? Version => AppInfo.Version;

    public async Task<IReadOnlyList<InstallationBackup>?> BackupsAsync(CancellationToken ct = default)
    {
        using (host.RunAs(BizActor.System(host.Actor.CompanyId)))
        {
            return [.. (await plans.ListAsync(ct)).Select(p => new InstallationBackup(p.Name, p.TargetName, p.IsEnabled, p.Scope == BackupScope.DatabaseAndFiles, p.Encrypted, p.NextRunAt))];
        }
    }
}
