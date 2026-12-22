using System.Net;
using System.Net.Http.Json;
using MatBiz.Contracts.Backup;
using MatBiz.Host;
using MatBiz.Host.Backup.Models;
using MatBiz.Host.Data;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.Extensions.DependencyInjection;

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
        var database = Assert.Single(answer!.Checks);
        Assert.Equal(("database", "down"), (database.Name, database.Status));
        Assert.False(string.IsNullOrEmpty(database.Message));
    }

    [DatabaseFact]
    public async Task Health_is_ok_with_the_database_and_every_migration()
    {
        await using var app = new BizFactory();

        var answer = await HealthAsync(app, HttpStatusCode.OK);

        Assert.Equal("ok", answer.Status);
        Assert.Equal(["database", "migrations"], answer.Checks.Select(c => c.Name));
        Assert.All(answer.Checks, c => Assert.Equal("ok", c.Status));
    }

    [DatabaseFact]
    public async Task Health_is_degraded_with_a_reason_after_a_failed_scheduled_backup()
    {
        await using var app = new BizFactory();
        await app.AsAsync(TestActors.System(null), async sp =>
        {
            var db = sp.GetRequiredService<HostDbContext>();
            var now = app.Clock.GetUtcNow().UtcDateTime;
            db.BackupRun.Add(new BackupRun { PlanName = "Nachts", TargetName = "NAS", Status = BackupRunStatus.Ok, StartedAt = now.AddDays(-2), FinishedAt = now.AddDays(-2), Manual = false });
            db.BackupRun.Add(new BackupRun { PlanName = "Nachts", TargetName = "NAS", Status = BackupRunStatus.Failed, Message = "share gone", StartedAt = now.AddDays(-1), FinishedAt = now.AddDays(-1), Manual = false });
            await db.SaveChangesAsync();
        });

        var answer = await HealthAsync(app, HttpStatusCode.OK);

        Assert.Equal("degraded", answer.Status);
        var backup = Assert.Single(answer.Checks, c => c.Name == "backup");
        Assert.Equal("degraded", backup.Status);
        Assert.Contains("Nachts", backup.Message, StringComparison.Ordinal);

        // a successful scheduled run afterwards makes it ok again; a manual one alone does not count
        await app.AsAsync(TestActors.System(null), async sp =>
        {
            var db = sp.GetRequiredService<HostDbContext>();
            db.BackupRun.Add(new BackupRun { PlanName = "Nachts", TargetName = "NAS", Status = BackupRunStatus.Ok, StartedAt = app.Clock.GetUtcNow().UtcDateTime, Manual = false });
            await db.SaveChangesAsync();
        });
        Assert.Equal("ok", (await HealthAsync(app, HttpStatusCode.OK)).Status);
    }

    [DatabaseFact]
    public async Task Health_is_degraded_while_an_event_waits_longer_than_an_hour()
    {
        await using var app = new BizFactory();

        // a company publishes its event; the dispatcher does not run in the tests, so it waits
        await app.CreateCompanyAsync("Wartet GmbH");
        Assert.Equal("ok", (await HealthAsync(app, HttpStatusCode.OK)).Status);

        app.Clock.Advance(TimeSpan.FromMinutes(61));
        var answer = await HealthAsync(app, HttpStatusCode.OK);

        Assert.Equal("degraded", answer.Status);
        var events = Assert.Single(answer.Checks, c => c.Name == "events");
        Assert.False(string.IsNullOrEmpty(events.Message));
    }

    private static async Task<MatHealth> HealthAsync(BizFactory app, HttpStatusCode expected)
    {
        using var response = await app.ApiClient().GetAsync(new Uri("/api/health", UriKind.Relative));
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MatHealth>(MatApiDefinition.Json))!;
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
