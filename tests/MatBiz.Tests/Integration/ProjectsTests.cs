using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Projects;
using MatBiz.Modules.Projects.Data;
using MatBiz.Modules.Projects.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Web.Services;
using MatBiz.Web.Services.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>Projects against a real PostgreSQL: numbering, budget and progress, hours booked by a person (never more than 24 a day), closed projects take no hours.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ProjectsTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DatabaseFact]
    public async Task Hours_are_booked_by_people_against_the_budget()
    {
        var tenant = await app.CreateTenantAsync("Projekte A");
        var key = await app.CreateKeyAsync(tenant, ProjectsModule.Permissions.Read, ProjectsModule.Permissions.Write, ProjectsModule.Permissions.Book);
        var client = app.ApiClient(key);

        var created = await (await client.PostAsJsonAsync("/api/v1/projects/projects", new { name = "Website-Relaunch", status = "Active", budgetHours = 10m, hourlyRate = 90m, customerName = "Werft Kranich" }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = created.GetProperty("id").GetInt64();
        Assert.Equal("P-00001", created.GetProperty("number").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/projects/projects", new { name = "Falsch", startDate = "2026-10-10", endDate = "2026-10-01" })).StatusCode);

        // A key belongs to no person: it cannot book hours.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/projects/times", new { projectId = id, hours = 2m })).StatusCode);

        var userId = await app.AsAdminInAsync(null, async sp =>
        {
            var user = await sp.GetRequiredService<UserService>().CreateAsync($"{Guid.NewGuid():N}@matbiz.test", "Paula Projekt", PlatformRole.User, "Ein-Langes-Passwort-2026");
            await sp.GetRequiredService<TenantService>().SetTenantsAsync(user.Id, [tenant]);
            return user.Id;
        });
        var progress = await app.WithScopeAsync(async sp =>
        {
            using var actor = sp.GetRequiredService<IPlatformContext>().RunAs(userId, tenant, "Paula", isAdmin: false);
            var projects = sp.GetRequiredService<ProjectService>();
            Assert.True((await projects.BookAsync(new TimeInput(id, null, 6m, "Konzept"))).Succeeded);
            Assert.True((await projects.BookAsync(new TimeInput(id, null, 2.5m, "Abstimmung", Billable: false))).Succeeded);
            Assert.False((await projects.BookAsync(new TimeInput(id, null, 16m, "Zu viel"))).Succeeded);
            Assert.False((await projects.BookAsync(new TimeInput(id, null, 0.1m, "Krumm"))).Succeeded);
            return ProjectService.ProgressOf((await projects.FindAsync(id))!);
        });
        Assert.Equal(8.5m, progress.BookedHours);
        Assert.Equal(85m, progress.Used);
        Assert.Equal(540m, progress.Value);

        await client.PutAsJsonAsync($"/api/v1/projects/projects/{id}", new { name = "Website-Relaunch", status = "Completed", budgetHours = 10m });
        var refused = await app.WithScopeAsync(async sp =>
        {
            using var actor = sp.GetRequiredService<IPlatformContext>().RunAs(userId, tenant, "Paula", isAdmin: false);
            return await sp.GetRequiredService<ProjectService>().BookAsync(new TimeInput(id, null, 1m, "Nachträglich"));
        });
        Assert.False(refused.Succeeded);
    }
}
