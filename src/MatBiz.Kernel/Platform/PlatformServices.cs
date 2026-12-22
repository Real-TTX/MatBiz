using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Platform;

/// <summary>Registering what MatBiz tells the platform (C-01): the catalogue, the clean-up and the seams for values, checks, lists and steps.</summary>
public static class PlatformServices
{
    /// <summary>A source of values (tiles) for the platform, scoped; several may be registered.</summary>
    public static IServiceCollection AddPlatformStateSource<T>(this IServiceCollection services)
        where T : class, IPlatformStateSource
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPlatformStateSource, T>());
        return services;
    }

    /// <summary>A check of <c>/api/health</c>, scoped; several may be registered.</summary>
    public static IServiceCollection AddPlatformHealthSource<T>(this IServiceCollection services)
        where T : class, IPlatformHealthSource
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPlatformHealthSource, T>());
        return services;
    }

    /// <summary>A list widget for the home screen of a shell, scoped.</summary>
    public static IServiceCollection AddPlatformListSource<T>(this IServiceCollection services)
        where T : class, IPlatformListSource
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPlatformListSource, T>());
        return services;
    }

    /// <summary>A step of the clean-up, scoped.</summary>
    public static IServiceCollection AddMaintenanceStep<T>(this IServiceCollection services)
        where T : class, IMaintenanceStep
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IMaintenanceStep, T>());
        return services;
    }

    /// <summary>The catalogue, the clean-up and the kernel's values of the events (called by <c>AddMatBizKernel</c>).</summary>
    internal static void AddPlatform(IServiceCollection services)
    {
        services.TryAddSingleton(sp => new PlatformCatalog(
            sp.GetRequiredService<ModuleRegistry>(), sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<PlatformCatalog>>()));
        services.TryAddSingleton<IPlatformCatalog>(sp => sp.GetRequiredService<PlatformCatalog>());
        services.AddDatabaseCache<PlatformCatalog>();
        services.TryAddScoped<IMaintenance>(sp => new Maintenance(sp.GetRequiredService<IBizHost>(), sp.GetServices<IMaintenanceStep>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IMaintenanceStep, IdempotencyMaintenance>(sp => new IdempotencyMaintenance(sp.GetRequiredService<Client.IdempotencyStore>())));

        services.TryAddScoped(sp => new EventPlatformValues(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IEventTopology>(), sp, sp.GetRequiredService<Data.KernelDbContext>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPlatformStateSource, EventPlatformValues>(sp => sp.GetRequiredService<EventPlatformValues>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPlatformHealthSource, EventPlatformValues>(sp => sp.GetRequiredService<EventPlatformValues>()));

        // the mail (K-20): mails given up
        services.TryAddScoped(sp => new Mail.MailPlatformValues(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<Data.KernelDbContext>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPlatformStateSource, Mail.MailPlatformValues>(sp => sp.GetRequiredService<Mail.MailPlatformValues>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPlatformHealthSource, Mail.MailPlatformValues>(sp => sp.GetRequiredService<Mail.MailPlatformValues>()));
    }
}
