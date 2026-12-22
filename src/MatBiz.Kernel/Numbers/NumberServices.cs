using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Numbers;

/// <summary>The registration of the number ranges (K-08).</summary>
public static class NumberServices
{
    /// <summary>
    /// A number range of the kernel itself (id <c>kernel</c>, always on): a module declares its ranges in its manifest
    /// (<c>module.NumberRange(…)</c>), a package of the kernel here.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="key">The key (<c>kernel.something</c>).</param>
    /// <param name="labelKey">The text key of its name.</param>
    /// <param name="defaultPattern">The pattern a company starts with (<c>X-{NNNNN}</c>).</param>
    public static IServiceCollection AddNumberRange(this IServiceCollection services, string key, string labelKey, string defaultPattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(labelKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultPattern);
        return services.DescribeKernel(b => b.NumberRange(key, labelKey, defaultPattern));
    }

    /// <summary>Registers <typeparamref name="T"/> as the <see cref="INumberUsage"/> of the range it names (scoped); the module that owns the range calls it.</summary>
    public static IServiceCollection AddNumberUsage<T>(this IServiceCollection services)
        where T : class, INumberUsage
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<INumberUsage, T>());
        return services;
    }

    /// <summary><see cref="INumbers"/>, <see cref="NumberRangeService"/> and the step of an edition for <c>numbers</c> (called by <c>AddMatBizKernel</c>).</summary>
    internal static void AddNumbers(IServiceCollection services)
    {
        services.TryAddScoped(sp => new NumberService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IModules>(), sp.GetServices<INumberUsage>()));
        services.TryAddScoped<INumbers>(sp => sp.GetRequiredService<NumberService>());
        services.TryAddScoped(sp => new NumberRangeService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<NumberService>(), sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<ICompanyClock>()));
        services.AddEditionStep<NumberEditionStep>();
    }
}
