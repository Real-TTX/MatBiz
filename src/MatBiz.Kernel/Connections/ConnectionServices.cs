using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Connections;

/// <summary>The registration of the connections (C-04).</summary>
public static class ConnectionServices
{
    /// <summary>A card of the page "Verbindungen" (scoped).</summary>
    /// <typeparam name="TCard">The class of the card.</typeparam>
    public static IServiceCollection AddConnectionCard<TCard>(this IServiceCollection services)
        where TCard : class, IConnectionCard
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IConnectionCard, TCard>();
        return services;
    }

    /// <summary>
    /// The last check of the connection <paramref name="id"/> is kept (<see cref="ConnectionChecks"/>): declares its four settings
    /// <c>connections.&lt;id&gt;.checkedAt</c>, <c>.checkState</c>, <c>.checkMessage</c> and <c>.checkNote</c>, which no form shows.
    /// </summary>
    public static IServiceCollection AddConnectionCheck(this IServiceCollection services, string id)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        foreach (var key in ConnectionChecks.KeysOf(id))
        {
            services.AddKernelSetting(new SettingDefinition(key, "connections.LastCheck", SettingType.Text) { Scope = SettingScope.Global, IsState = true });
        }

        return services;
    }

    /// <summary>The services of the page: <see cref="ConnectionsService"/> and <see cref="ConnectionChecks"/>.</summary>
    internal static void AddConnections(IServiceCollection services)
    {
        services.TryAddScoped<ConnectionsService>();
        services.TryAddScoped(sp => new ConnectionChecks(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<SettingsStore>(),
            sp.GetRequiredService<ILogger<ConnectionChecks>>()));
    }
}
