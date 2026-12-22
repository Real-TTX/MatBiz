using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Settings;

/// <summary>The registration of the settings (K-09).</summary>
internal static class SettingsServices
{
    /// <summary>
    /// The kernel's settings (<see cref="KernelSettings"/>) as part of its manifest, <see cref="ISecretProtector"/> (the host
    /// registers data protection and its key ring), the cache, <see cref="SettingsService"/>, <see cref="IModuleSettings{TModule}"/>,
    /// <see cref="IKernelSettings"/>, <see cref="SettingsDirectory"/> and the entries of the kernel's pages.
    /// </summary>
    public static void AddSettings(IServiceCollection services)
    {
        services.DescribeKernel(b =>
        {
            foreach (var setting in KernelSettings.Definitions)
            {
                b.Setting(setting);
            }
        });
        services.AddSingleton(new SettingOverride(KernelManifest.ModuleId, KernelSettings.PublicUrl, KernelSettings.PublicUrlVariable));
        foreach (var entry in SettingsEntries.Kernel)
        {
            services.AddSettingsEntry(entry);
        }

        services.TryAddSingleton<ISecretProtector, SecretProtector>();
        services.TryAddSingleton<SettingsCache>();
        services.AddDatabaseCache<SettingsCache>();
        services.TryAddScoped(sp => new SettingsStore(
            sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IModules>(), sp.GetRequiredService<SettingsCache>(),
            sp.GetRequiredService<ISecretProtector>(), sp.GetServices<SettingOverride>(), sp.GetService<IConfiguration>()));
        services.TryAddScoped(sp => new SettingsService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<SettingsStore>(),
            sp.GetRequiredService<IModules>(), sp.GetRequiredService<ISecretProtector>(), sp.GetRequiredService<IAuditLog>()));
        services.TryAddScoped(typeof(IModuleSettings<>), typeof(ModuleSettings<>));
        services.TryAddScoped<IKernelSettings, KernelSettingValues>();
        services.TryAddScoped(sp => new SettingsDirectory(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IModules>(), sp.GetServices<SettingsEntry>()));
    }
}
