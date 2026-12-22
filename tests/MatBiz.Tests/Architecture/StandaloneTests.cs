using System.Net;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Architecture;

/// <summary>MatBiz runs on its own: without any variable of the platform (MatCloud, MatIdentity, MatSMTP) and on an empty data folder.</summary>
public sealed class StandaloneTests
{
    private static readonly string[] PlatformVariables = ["MAT_API_KEY", "MAT_PUBLIC_URL", "MAT_INTERNAL_URL", "MAT_FRAME_ANCESTORS"];

    private static readonly string[] PlatformPrefixes = ["MATIDENTITY_", "MATSMTP_"];

    [DatabaseFact]
    public async Task The_app_starts_without_any_platform_variable()
    {
        using var _ = WithoutPlatformVariables();
        await using var db = await TestDb.CreateAsync();
        await using var app = new TestApp(db, sample: false);
        var client = app.CreateClient();

        using var health = await client.GetAsync(new Uri("/api/health", UriKind.Relative));
        using var home = await client.GetAsync(new Uri("/", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
    }

    [DatabaseFact]
    public async Task The_app_starts_with_an_empty_data_folder()
    {
        await using var db = await TestDb.CreateAsync();
        await using var app = new TestApp(db, sample: false);
        Directory.CreateDirectory(app.DataDirectory);
        Assert.Empty(Directory.EnumerateFileSystemEntries(app.DataDirectory));
        var client = app.CreateClient();

        using var health = await client.GetAsync(new Uri("/api/health", UriKind.Relative));
        using var home = await client.GetAsync(new Uri("/", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
    }

    /// <summary>Removes the platform's variables from the environment of this process until the result is disposed.</summary>
    private static Restore WithoutPlatformVariables()
    {
        var names = Environment.GetEnvironmentVariables().Keys.Cast<object>().Select(k => k.ToString()!)
            .Where(n => PlatformVariables.Contains(n, StringComparer.OrdinalIgnoreCase)
                        || PlatformPrefixes.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var before = names.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        foreach (var name in names)
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        return new Restore(before);
    }

    private sealed class Restore(Dictionary<string, string?> before) : IDisposable
    {
        public void Dispose()
        {
            foreach (var (name, value) in before)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}
