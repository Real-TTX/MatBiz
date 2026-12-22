using System.Net;
using System.Net.Http.Json;
using MatBiz.Host;
using MatBiz.Tests.Support;
using MatPlatform;

namespace MatBiz.Tests.Smoke;

public sealed class HealthTests
{
    [DatabaseFact]
    public async Task The_app_starts_and_answers_health()
    {
        await using var db = await TestDb.CreateAsync();
        await using var app = new TestApp(db, sample: false);

        using var response = await app.CreateClient().GetAsync(new Uri("/api/health", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var answer = await response.Content.ReadFromJsonAsync<MatHealth>();
        Assert.Equal("ok", answer?.Status);
        Assert.Equal("matbiz", answer?.App);
        Assert.Equal(AppInfo.Version, answer?.Version);
        Assert.False(string.IsNullOrWhiteSpace(answer?.Version));
    }

    [DatabaseFact]
    public async Task The_start_creates_a_missing_database()
    {
        await using var db = TestDb.Reserve();
        Assert.False(await db.ExistsAsync());

        await using var app = new TestApp(db, sample: false);
        using var response = await app.CreateClient().GetAsync(new Uri("/api/health", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await db.ExistsAsync());
    }

    [Fact]
    public async Task Health_is_down_without_a_database()
    {
        await using var app = new TestApp(db: null, sample: false);

        using var response = await app.CreateClient().GetAsync(new Uri("/api/health", UriKind.Relative));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var answer = await response.Content.ReadFromJsonAsync<MatHealth>();
        Assert.Equal("down", answer?.Status);
    }

    [Fact]
    public async Task The_healthcheck_command_fails_when_nothing_answers()
    {
        var before = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", "http://localhost:1");
        try
        {
            Assert.Equal(1, await HealthCheck.RunAsync());
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", before);
        }
    }
}
