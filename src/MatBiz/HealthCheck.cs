using System.Reflection;
using System.Text.RegularExpressions;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Host;

/// <summary>The build: <c>0.1.42-20261019</c> (release), <c>nightly-42-20261019</c> (development) or <c>local-20261019</c>.</summary>
public static class AppInfo
{
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "local";
}

/// <summary>
/// <c>GET /api/health</c> (anonymous): 200 with <c>{ "status": "ok", "version": … }</c>, 503 with <c>"down"</c> when the database does not
/// answer. And the command <c>dotnet MatBiz.dll --healthcheck</c> of the container, which asks it: exit code 0 = healthy, 1 = not.
/// Until F-05 replaces it with the platform's endpoint.
/// </summary>
public static partial class HealthCheck
{
    public const string Path = "/api/health";

    [GeneratedRegex(@":(\d+)")]
    private static partial Regex PortRegex();

    /// <summary>Maps <see cref="Path"/>.</summary>
    public static IEndpointRouteBuilder MapHealth(this IEndpointRouteBuilder routes)
    {
        routes.MapGet(Path, async (IBizHost host, CancellationToken ct) =>
        {
            var up = await BizDatabase.CanConnectAsync(host.ConnectionString, ct);
            return Results.Json(
                new HealthAnswer(up ? "ok" : "down", AppInfo.Version),
                statusCode: up ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        });
        return routes;
    }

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

    /// <summary>The answer of <see cref="Path"/>.</summary>
    public sealed record HealthAnswer(string Status, string Version);
}
