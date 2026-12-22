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
    /// Registers the core services of MatBiz: the kernel's database and the migrator, the change log, the audit log (the sink of
    /// every save, <see cref="IAuditLog"/> and <see cref="AuditTrail"/>), the companies (K-02), files and attachments (K-15) and the default layout of the database (<see cref="BizDataOptions"/>; a host that wants a prefix registers its own).
    /// </summary>
    public static IServiceCollection AddMatBizKernel(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<Demo.DemoSeeder>();

        services.TryAddSingleton(new BizDataOptions());
        services.TryAddScoped<IAuditSink, AuditLogSink>();
        services.TryAddScoped<IAuditLog, AuditLogWriter>();
        services.TryAddScoped<BizDbDependencies>();
        services.TryAddScoped<IChangeLog, ChangeLogReader>();
        services.AddBizDbContext<KernelDbContext>(BizContextType.KernelOrder);
        services.TryAddScoped(sp => new AuditTrail(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>()));
        Companies.CompanyServices.AddCompanies(services);
        Files.FileServices.AddFiles(services);
        services.TryAddSingleton(sp => new BizMigrator(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetServices<BizContextType>(),
            sp.GetRequiredService<ILogger<BizMigrator>>()));
        return services;
    }
}
