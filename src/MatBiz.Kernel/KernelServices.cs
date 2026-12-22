using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Changes;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel;

/// <summary>The services of the kernel. The host registers its <see cref="Hosting.IBizHost"/> (scoped) itself.</summary>
public static class KernelServices
{
    /// <summary>
    /// Registers the core services of MatBiz: the kernel's database and the migrator, the change log, the audit sink (keeps nothing until
    /// K-14) and the default layout of the database (<see cref="BizDataOptions"/>; a host that wants a prefix registers its own).
    /// </summary>
    public static IServiceCollection AddMatBizKernel(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<Demo.DemoSeeder>();

        services.TryAddSingleton(new BizDataOptions());
        services.TryAddSingleton<IAuditSink>(NoAuditSink.Instance);
        services.TryAddScoped<BizDbDependencies>();
        services.TryAddScoped<IChangeLog, ChangeLogReader>();
        services.AddBizDbContext<KernelDbContext>(BizContextType.KernelOrder);
        services.TryAddSingleton(sp => new BizMigrator(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetServices<BizContextType>(),
            sp.GetRequiredService<ILogger<BizMigrator>>()));
        return services;
    }
}
