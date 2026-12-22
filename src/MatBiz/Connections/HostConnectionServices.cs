using MatBiz.Host.Platform;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Settings;
using MatPlatform;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Host.Connections;

/// <summary>Registering the connections of the standalone MatBiz (C-04).</summary>
internal static class HostConnectionServices
{
    /// <summary>The longest time a question to MatCloud may take: somebody waits on the page for it.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The account of MatCloud as <see cref="ICloudAccount"/>: MatPlatform's <c>MatCloudConnection</c> as the app <c>matbiz</c> with its file in the data
    /// folder, the running sign-in, the card and its last check. Its HTTP client follows no redirect (the key of the device would go along to
    /// another host), keeps no cookies, writes no header to a log and reads answers through <see cref="CloudAnswers"/>.
    /// </summary>
    public static IServiceCollection AddMatBizConnections(this IServiceCollection services, HostSettings host, IConfiguration configuration)
    {
        services.AddMatCloudConnection(o =>
        {
            o.App = "matbiz";
            o.AppName = "MatBiz";
            o.AppVersion = AppInfo.Version;
            o.DataDirectory = host.DataDirectory;
            o.PublicUrl = configuration[KernelSettings.PublicUrlVariable];
            o.RequestTimeout = RequestTimeout;
        });
        services.AddHttpClient(MatCloudConnection.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
            .AddHttpMessageHandler(() => new CloudAnswers())
            .RedactLoggedHeaders(_ => true);

        services.TryAddSingleton<CloudSignIn>();
        services.TryAddScoped<ICloudAccount, MatCloudAccount>();
        services.AddConnectionCheck(MatCloudAccount.ConnectionId);
        services.AddConnectionCard<MatCloudCard>();
        return services;
    }
}
