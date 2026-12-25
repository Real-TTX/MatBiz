using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Projects;

/// <summary>A role with one right of the module (E-05): booking alone, and managing alone, are each enough for what they say.</summary>
[Collection(ProjectsCollection.Name)]
public sealed class ProjectRightsTests(ProjectsFactory app)
{
    private const string Times = ProjectsFactory.ProjectsApi + "times";

    [DatabaseFact]
    public async Task Booking_alone_is_enough_for_the_own_week_and_the_stopwatch()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin, p => p with { Name = "Halle 4", BudgetAmount = 777m });
        var theirs = await app.BookAsync(admin, project.Id, 4m, text: "Geheim");
        var fitter = await PersonWithAsync(company, ProjectsModule.Book);
        Assert.Equal([ProjectsModule.Book], fitter.Rights.Where(r => r.StartsWith("projects.", StringComparison.Ordinal)));

        // the service: the choice without customers, one's own hours, the stopwatch
        var choice = Assert.Single(await app.TimesAsync(fitter, t => t.ChoicesAsync()));
        Assert.Equal((project.Number, "Halle 4", null), (choice.Number, choice.Name, choice.ContactName));
        var own = await app.BookAsync(fitter, project.Id, 1m, text: "Kabel");
        own = await app.UpdateAsync(fitter, own, t => t with { Hours = 1.5m });
        Assert.True(own.CanChange);
        await app.TimerAsync(fitter, t => t.StartAsync(new TimerInput(project.Id)));
        app.GoTo(app.Clock.GetUtcNow().AddMinutes(30));
        Assert.Equal(0.5m, (await app.TimerAsync(fitter, t => t.StopAsync())).Sum(t => t.Hours));
        Assert.Equal(2m, (await app.TimesAsync(fitter, t => t.WeekAsync(Today))).Hours);

        // the pages
        using var client = app.ClientAs(fitter);
        Assert.Contains("href=\"/projects/Times\"", await client.TextAsync("/"), StringComparison.Ordinal);
        foreach (var page in new[] { "/projects/Times", "/projects/Times/Edit", $"/projects/Times/Edit?id={own.Id}" })
        {
            var html = await client.AssertPageAsync(page);
            Assert.DoesNotContain("Geheim", html, StringComparison.Ordinal);
            Assert.DoesNotContain("777,00", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Elbblick", html, StringComparison.Ordinal);
        }

        using (var booked = await client.PostFormAsync(
                   "/projects/Times", new Dictionary<string, string> { ["ProjectId"] = project.Id.ToString(), ["WorkDate"] = "2026-06-15", ["Hours"] = "2", ["Billable"] = "true" }, "/projects/Times?handler=Book"))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/projects/Times?week=2026-06-15"), (booked.StatusCode, booked.Headers.Location?.ToString()));
        }

        // the API
        Assert.Equal(4m, (await client.GetJsonAsync<JsonElement>(Times + "/week")).GetProperty("hours").GetDecimal());
        Assert.Equal(project.Id, Assert.Single((await client.GetJsonAsync<JsonElement>(Times + "/projects")).EnumerateArray()).GetProperty("id").GetGuid());
        using (var started = await client.PostJsonAsync(ProjectsFactory.ProjectsApi + "timer/start", new { projectId = project.Id }))
        {
            Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        }

        // and nothing else: not the projects, not the hours of others
        foreach (var url in new[] { "/projects", $"/projects/Details?id={project.Id}", "/projects/Times/All", ProjectsFactory.ProjectsApi + "projects", $"{Times}/week?person={TestActors.AdminId}" })
        {
            using var refused = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal((url, HttpStatusCode.Forbidden), (url, refused.StatusCode));
        }

        using (var hidden = await client.GetAsync(new Uri($"{Times}/{theirs.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        Assert.Equal("not_found", await CodeAsync(() => app.UpdateAsync(fitter, theirs, t => t with { Hours = 1m })));
        Assert.Equal("forbidden", await CodeAsync(() => app.BookAsync(fitter, project.Id, 1m, person: TestActors.AdminId)));
        Assert.Equal("forbidden", await CodeAsync(() => app.TimesAsync(fitter, t => t.ListAsync(ListRequest.Default))));
    }

    [DatabaseFact]
    public async Task Managing_alone_is_enough_for_projects_money_and_the_hours_of_others()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var anna = await app.PersonAsync(company, "staff");
        var project = await app.ProjectAsync(admin, p => p with { Name = "Halle 4" });
        var hers = await app.BookAsync(anna, project.Id, 3m, text: "Plan");
        var planner = await PersonWithAsync(company, ProjectsModule.Write);
        Assert.False(planner.Has(ProjectsModule.Book));

        // rate and budget
        var changed = await app.ChangeAsync(planner, project.Id, p => p with { HourlyRate = 100m, BudgetAmount = 600m });
        Assert.Equal((300m, 50), (changed.Value, changed.AmountPercent));

        // the hours of others, in the service, on the pages and through the API
        Assert.True(Assert.Single(await app.EntriesAsync(planner, project.Id)).CanChange);
        hers = await app.UpdateAsync(planner, hers, t => t with { Hours = 3.5m });
        Assert.Equal((anna.PersonId!.Value, 3.5m), (hers.PersonId, hers.Hours));
        Assert.Equal(anna.PersonId, (await app.BookAsync(planner, project.Id, 1m, person: anna.PersonId)).PersonId);
        using var client = app.ClientAs(planner);
        Assert.Contains("href=\"/projects\"", await client.TextAsync("/"), StringComparison.Ordinal);
        await client.AssertPageAsync("/projects", "Projekte");
        await client.AssertPageAsync($"/projects/Edit?id={project.Id}");
        Assert.Contains("data-time-new", await client.AssertPageAsync($"/projects/Details?id={project.Id}"), StringComparison.Ordinal);
        Assert.Contains($"/projects/Times/Edit?id={hers.Id}", await client.AssertPageAsync("/projects/Times/All"), StringComparison.Ordinal);
        Assert.Contains("href=\"/projects/Times/All\"", await client.AssertPageAsync($"/projects/Times/Edit?id={hers.Id}"), StringComparison.Ordinal);
        using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{Times}/{hers.Id}", new { projectId = project.Id, hours = 4, revision = hers.Revision }))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var deleted = await client.SendJsonAsync(HttpMethod.Delete, $"{Times}/{hers.Id}", new { }))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        // the stopwatch is for who books hours of their own
        Assert.Equal("forbidden", await CodeAsync(() => app.TimerAsync(planner, t => t.StartAsync(new TimerInput(project.Id)))));

        // a key with that right alone reads projects as well
        var key = await app.AsAsync(admin, sp => sp.GetRequiredService<ApiKeyService>().CreateAsync(new ApiKeyInput("Planung", [ProjectsModule.Write])));
        var identity = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<ApiKeyService>().AuthenticateAsync(key.Secret));
        Assert.Equal([ProjectsModule.Read, ProjectsModule.Write], identity!.Rights.Order(StringComparer.Ordinal));
    }

    private async Task<BizActor> PersonWithAsync(long company, string right)
    {
        var name = "nur-" + right.Split('.')[^1];
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var roles = sp.GetRequiredService<RoleService>();
            var role = await roles.SaveAsync(new RoleInput { Key = name, Name = name }, revision: null);
            await roles.SetRightsAsync(role.Id, [right], role.Revision);
            return true;
        });
        return await app.PersonAsync(company, name);
    }
}
