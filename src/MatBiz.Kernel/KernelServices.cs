using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel;

/// <summary>The services of the kernel. The host registers its <see cref="Hosting.IBizHost"/> (scoped) itself.</summary>
public static class KernelServices
{
    /// <summary>Registers the core services of MatBiz.</summary>
    public static IServiceCollection AddMatBizKernel(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<Demo.DemoSeeder>();
        return services;
    }
}
