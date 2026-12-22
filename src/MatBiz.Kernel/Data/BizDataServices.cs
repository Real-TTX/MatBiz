using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Data;

/// <summary>Registering a database of MatBiz.</summary>
public static class BizDataServices
{
    /// <summary>
    /// Registers <typeparamref name="TContext"/> (scoped): its connection comes from <see cref="IBizHost.ConnectionString"/>, its migration
    /// history lives in its own schema, and <see cref="BizMigrator"/> migrates it at the start, after the kernel.
    /// </summary>
    public static IServiceCollection AddBizDbContext<TContext>(this IServiceCollection services)
        where TContext : BizDbContext =>
        services.AddBizDbContext<TContext>(BizContextType.ModuleOrder);

    internal static IServiceCollection AddBizDbContext<TContext>(this IServiceCollection services, int order)
        where TContext : BizDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(d => d.ImplementationInstance is BizContextType known && known.Type == typeof(TContext)))
        {
            return services;
        }

        // no options here: BizDbContext.OnConfiguring takes the connection from the host of the scope
        services.AddDbContext<TContext>();
        services.AddSingleton(new BizContextType(typeof(TContext), order));
        return services;
    }
}

/// <summary>A registered database and when it is migrated: the kernel first, then every module in the order of registration.</summary>
/// <param name="Type">The context.</param>
/// <param name="Order"><see cref="KernelOrder"/> for the kernel, <see cref="ModuleOrder"/> for a module.</param>
internal sealed record BizContextType(Type Type, int Order)
{
    public const int KernelOrder = 0;

    public const int ModuleOrder = 1;
}
