using MatBiz.Contracts.Settings;
using MatBiz.Host.Accounts.Web;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Platform;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Host.Backup;

/// <summary>
/// Looks every minute whether a plan is due and runs it, as the system (port of generation 2's <c>BackupScheduler</c>). It lives as long as the
/// application; a failure of one tick never ends it.
/// </summary>
internal sealed class BackupScheduler(IServiceScopeFactory scopes, TimeProvider clock, ILogger<BackupScheduler> logger) : BackgroundService
{
    /// <summary>The time between two looks.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceAsync(stoppingToken);
                await Task.Delay(Tick, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the application is stopping
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
            {
                await scope.ServiceProvider.GetRequiredService<IBackups>().RunDueAsync(ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The backup scheduler failed; it tries again at the next tick.");
        }
    }
}

/// <summary>Registering the backup of the standalone MatBiz (K-19).</summary>
internal static class BackupServices
{
    /// <summary>
    /// The services behind <see cref="IBackups"/>, <see cref="IBackupTargets"/> and <see cref="IBackupPlans"/> (the tables are in the host's
    /// database, <c>AddMatBizAccounts</c>), the stores, the scheduler and the 403 of the pages under <c>/Settings/Backup</c> for everybody but an
    /// administrator of the installation.
    /// </summary>
    public static IServiceCollection AddMatBizBackup(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(BackupOptions.Section).Get<BackupOptions>() ?? new BackupOptions();
        services.TryAddSingleton(options);
        services.TryAddSingleton<BackupLock>();
        services.TryAddSingleton(sp => new BackupPaths(sp.GetRequiredService<HostSettings>().DataDirectory, sp.GetRequiredService<BackupOptions>().TempDirectory));
        services.TryAddSingleton<BackupSecrets>();
        services.TryAddScoped<DatabaseArchive>();
        services.TryAddScoped<BackupStoreFactory>();

        // C-05: MatCloud as a target (over the account of the connection), its state for the pages, its point of "Zu erledigen"
        services.AddScoped<IBackupStoreProvider, MatCloudBackupStoreProvider>();
        services.TryAddScoped<CloudBackups>();

        // C-10: the last days on a NAS for the card of the connection
        services.TryAddScoped<NasBackups>();
        services.AddTodoSource<CloudBackupTodos>();
        services.TryAddScoped<BackupService>();
        services.TryAddScoped<IBackups>(sp => sp.GetRequiredService<BackupService>());
        services.TryAddScoped<IBackupTargets, BackupTargetService>();
        services.TryAddScoped<IBackupPlans, BackupPlanService>();
        services.AddHostedService<BackupScheduler>();

        // S-03: the procedure documentation names version and backup
        services.Replace(ServiceDescriptor.Scoped<IInstallation, HostInstallation>());

        // C-01: the last backup as a tile of the platform, a failed scheduled run in its health
        services.AddPlatformStateSource<BackupPlatformValues>();
        services.AddPlatformHealthSource<BackupPlatformValues>();

        // the entry of the page "Settings" (K-09): a page of the installation, for administrators only
        services.AddSettingsEntry(new SettingsEntry("backup", "backup.Entry", "backup.Entry.Text", "archive", "/Settings/Backup", null, SettingsGroup.Technical, 50));

        // PostConfigure: AddRazorPages sets its conventions up after this
        services.PostConfigure<RazorPagesOptions>(o => o.Conventions.AddFolderApplicationModelConvention("/Settings/Backup", m => m.Filters.Add(new AdministratorsOnly())));
        return services;
    }
}
