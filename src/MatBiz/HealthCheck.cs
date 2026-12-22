using System.Reflection;
using System.Text.RegularExpressions;
using MatBiz.Host.Platform;

namespace MatBiz.Host;

/// <summary>The build: <c>0.1.42-20261019</c> (release), <c>nightly-42-20261019</c> (development) or <c>local-20261019</c>.</summary>
public static class AppInfo
{
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "local";
}

/// <summary>
/// The command <c>dotnet MatBiz.dll --healthcheck</c> of the container: it asks <c>GET /api/health</c> of MatPlatform (anonymous; 200 for <c>ok</c> and
/// <c>degraded</c>, 503 for <c>down</c>, see <see cref="AppPlatform.CheckHealthAsync"/>). Exit code 0 = healthy, 1 = not.
/// </summary>
public static partial class HealthCheck
{
    public const string Path = "/api/health";

    [GeneratedRegex(@":(\d+)")]
    private static partial Regex PortRegex();

    /// <summary>Asks the running app on this machine; 0 when it answers 200, else 1.</summary>
    public static async Task<int> RunAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var response = await http.GetAsync(new Uri($"http://localhost:{LocalPort()}{Path}"));
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }

    /// <summary>The port of ASPNETCORE_URLS when it is set, else MATBIZ_PORT, else 2501.</summary>
    private static int LocalPort()
    {
        var match = PortRegex().Match(Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? string.Empty);
        return match.Success && int.TryParse(match.Groups[1].Value, out var port) ? port : HostSettings.Port;
    }
}
