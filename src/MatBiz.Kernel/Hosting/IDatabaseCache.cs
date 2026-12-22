using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Hosting;

/// <summary>
/// Something that keeps rows of the database in memory for the life of the process (settings, the state of the modules, the ids of companies).
/// A restore of a backup (K-19) replaces the whole database underneath: then every such cache forgets what it holds. Register the singleton
/// with <see cref="DatabaseCaches.AddDatabaseCache{T}"/>.
/// </summary>
public interface IDatabaseCache
{
    /// <summary>Forgets everything; the next read goes to the database.</summary>
    void Clear();
}

/// <summary>Registering the caches of the database.</summary>
public static class DatabaseCaches
{
    /// <summary>Registers the singleton <typeparamref name="T"/> (registered by the caller) as an <see cref="IDatabaseCache"/>.</summary>
    public static IServiceCollection AddDatabaseCache<T>(this IServiceCollection services)
        where T : class, IDatabaseCache
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDatabaseCache, T>(sp => sp.GetRequiredService<T>()));
        return services;
    }
}
