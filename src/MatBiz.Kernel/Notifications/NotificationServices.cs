using System.Globalization;
using MatBiz.Contracts.People;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Notifications;

/// <summary>
/// The configuration of the notifications, section <c>Notifications</c> (<c>MATBIZ__Notifications__KeepDays</c>): how long read notifications
/// are kept. A setting in the interface comes with K-09 later; a test may register an instance of its own.
/// </summary>
public sealed class NotificationOptions
{
    /// <summary>The section of the configuration.</summary>
    public const string Section = "Notifications";

    /// <summary>The days when nobody says otherwise.</summary>
    public const int DefaultKeepDays = 30;

    /// <summary>The days read notifications are kept (1 to 365).</summary>
    public int KeepDays { get; init; } = DefaultKeepDays;

    /// <summary><see cref="KeepDays"/> within 1 to 365.</summary>
    public int KeepDaysClamped => Math.Clamp(KeepDays, 1, 365);

    /// <summary>The options of <paramref name="configuration"/>; a value that is no number counts as the default.</summary>
    public static NotificationOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return int.TryParse(configuration[Section + ":KeepDays"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)
            ? new NotificationOptions { KeepDays = days }
            : new NotificationOptions();
    }
}

/// <summary>The registration of the notifications (K-17).</summary>
internal static class NotificationServices
{
    /// <summary><see cref="INotifications"/>, the options and <see cref="NotificationDispatcher"/> as the kernel's handler of every event.</summary>
    public static void AddNotifications(IServiceCollection services, IConfiguration configuration)
    {
        services.DescribeKernel(kernel => kernel.On<NotificationDispatcher>("*"));
        services.TryAddSingleton(NotificationOptions.From(configuration));
        services.TryAddScoped<INotifications>(sp => new NotificationService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IEventCatalog>(), sp.GetRequiredService<IModules>()));
        services.TryAddScoped(sp => new NotificationDispatcher(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IEventCatalog>(), sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<IAccounts>(), sp.GetRequiredService<IPeopleReader>(), sp.GetRequiredService<IRightsResolver>(),
            sp.GetRequiredService<Todos.TodoService>(), sp.GetRequiredService<NotificationOptions>()));
    }
}
