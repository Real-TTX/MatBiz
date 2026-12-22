using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.DataProtection;

namespace MatBiz.Host.Backup;

/// <summary>The section <c>Backup</c> of the configuration.</summary>
public sealed class BackupOptions
{
    /// <summary>The name of the section.</summary>
    public const string Section = "Backup";

    /// <summary>The temporary folder of backups and restores (<c>Backup:TempDirectory</c>); empty: <c>{data}/tmp</c>.</summary>
    public string? TempDirectory { get; set; }

    /// <summary>The time zone of the installation the times of the plans are in (IANA).</summary>
    public string TimeZone { get; set; } = BizActor.DefaultTimeZone;

    /// <summary>The zone of <see cref="TimeZone"/>; UTC when it is unknown.</summary>
    public TimeZoneInfo Zone => TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;
}

/// <summary>
/// The one gate of backups and restores of this process: never two runs, or a run and a restore, at the same time. A singleton, so two apps in
/// one process (the tests) do not wait for each other.
/// </summary>
public sealed class BackupLock : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Whether a run or a restore is going on.</summary>
    public bool IsBusy => _gate.CurrentCount == 0;

    /// <summary>Takes the gate when it is free; null when it is not. Dispose the answer to give it back.</summary>
    public IDisposable? TryEnter() => _gate.Wait(0) ? new Release(_gate) : null;

    public void Dispose() => _gate.Dispose();

    private sealed class Release(SemaphoreSlim gate) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                gate.Release();
            }
        }
    }
}

/// <summary>The passwords of targets and the passphrases of plans, protected with the key ring of the installation (never in the clear in the database).</summary>
internal sealed class BackupSecrets(IDataProtectionProvider provider)
{
    /// <summary>The purpose of the password of a target.</summary>
    public const string TargetPurpose = "MatBiz.Backup.Target.v1";

    /// <summary>The purpose of the passphrase of a plan.</summary>
    public const string PlanPurpose = "MatBiz.Backup.Plan.v1";

    private readonly IDataProtector _targets = provider.CreateProtector(TargetPurpose);
    private readonly IDataProtector _plans = provider.CreateProtector(PlanPurpose);

    public string ProtectPassword(string value) => _targets.Protect(value);

    public string? UnprotectPassword(string? value) => string.IsNullOrEmpty(value) ? null : _targets.Unprotect(value);

    public string ProtectPassphrase(string value) => _plans.Protect(value);

    public string? UnprotectPassphrase(string? value) => string.IsNullOrEmpty(value) ? null : _plans.Unprotect(value);
}
