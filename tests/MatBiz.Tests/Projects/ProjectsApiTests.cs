using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Projects;
using MatBiz.Tests.Client;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Projects;

/// <summary>The API of the module (E-05): revisions, rights, the module switched off, hours of others and money.</summary>
[Collection(ProjectsCollection.Name)]
public sealed class ProjectsApiTests(ProjectsFactory app)
{
    private const string Projects = ProjectsFactory.ProjectsApi + "projects";

    private const string Times = ProjectsFactory.ProjectsApi + "times";

    private const string Timer = ProjectsFactory.ProjectsApi + "timer";

    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict_with_the_current_state()
    {
        var company = await app.ProjectCompanyAsync();
        using var client = app.ClientAs(TestActors.Admin(company));
        var id = Guid.CreateVersion7();
        JsonElement project;
        using (var post = await client.PostJsonAsync(Projects, new { id, name = "Umbau", budgetHours = 10 }))
        {
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            project = await post.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json);
        }

        using (var again = await client.PostJsonAsync(Projects, new { id, name = "Noch einmal" }))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        var revision = project.GetProperty("revision").GetInt64();
        using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{Projects}/{id}", new { name = "Neubau", revision }))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var stale = await client.SendJsonAsync(HttpMethod.Put, $"{Projects}/{id}", new { name = "Alt", revision }))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("Neubau", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("current").GetProperty("name").GetString());
        }

        // the same for hours, sent twice with one id
        var time = Guid.CreateVersion7();
        foreach (var expected in new[] { HttpStatusCode.Created, HttpStatusCode.OK })
        {
            using var booked = await client.PostJsonAsync(Times, new { id = time, projectId = id, hours = 2.5 });
            Assert.Equal(expected, booked.StatusCode);
        }

        var entry = await client.GetJsonAsync<JsonElement>($"{Times}/{time}");
        Assert.Equal(("2026-06-15", "Open"), (entry.GetProperty("workDate").GetString(), entry.GetProperty("state").GetString()));
        var old = entry.GetProperty("revision").GetInt64();
        using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{Times}/{time}", new { projectId = id, hours = 3, revision = old }))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var stale = await client.SendJsonAsync(HttpMethod.Put, $"{Times}/{time}", new { projectId = id, hours = 4, revision = old }))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal(3m, (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("current").GetProperty("hours").GetDecimal());
        }

        Assert.Equal(3m, (await client.GetJsonAsync<JsonElement>($"{Projects}/{id}")).GetProperty("bookedHours").GetDecimal());
        using (var bad = await client.PostJsonAsync(Times, new { projectId = id, hours = 0.1 }))
        {
            await ClientKit.ProblemAsync(bad, HttpStatusCode.UnprocessableEntity, "invalid_hours");
        }

        using (var free = await client.PostJsonAsync(Projects, new { name = "Kostenlos", hourlyRate = 0 }))
        {
            var problem = await ClientKit.ProblemAsync(free, HttpStatusCode.UnprocessableEntity, "out_of_range");
            Assert.Equal("Buche kostenlose Stunden als nicht abrechenbar.", problem.GetProperty("detail").GetString());
        }
    }

    [DatabaseFact]
    public async Task Hours_of_others_and_money_need_the_right_to_write()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin, p => p with { BudgetAmount = 1000m });
        var theirs = await app.BookAsync(admin, project.Id, 4m);
        using var client = app.ClientAs(TestActors.Person(company, ProjectsFactory.Booking));
        Assert.Equal(0, (await client.GetJsonAsync<JsonElement>(Times)).GetProperty("total").GetInt32());
        using (var hidden = await client.GetAsync(new Uri($"{Times}/{theirs.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        var seen = await client.GetJsonAsync<JsonElement>($"{Projects}/{project.Id}");
        Assert.Equal(4m, seen.GetProperty("bookedHours").GetDecimal());
        foreach (var money in new[] { "rate", "hourlyRate", "value", "unbilledValue", "budgetAmount", "amountPercent" })
        {
            Assert.True(!seen.TryGetProperty(money, out var value) || value.ValueKind == JsonValueKind.Null, money);
        }

        foreach (var (method, url) in new[]
                 {
                     (HttpMethod.Post, Projects), (HttpMethod.Put, $"{Projects}/{project.Id}"), (HttpMethod.Delete, $"{Projects}/{project.Id}"), (HttpMethod.Post, $"{Projects}/{project.Id}/milestones"),
                     (HttpMethod.Post, $"{Projects}/{project.Id}/bill"),
                 })
        {
            using var refused = await client.SendJsonAsync(method, url, new { name = "Nein" });
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        foreach (var url in new[] { $"{Projects}/{project.Id}/billing/preview", $"{Projects}/{project.Id}/billing/runs", $"{Times}/week?person={TestActors.AdminId}" })
        {
            using var refused = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        // somebody who reads only, and nobody at all
        using var reader = app.ClientAs(TestActors.Person(company, ProjectsModule.Read));
        using (var refused = await reader.PostJsonAsync(Times, new { projectId = project.Id, hours = 1 }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        // a key names the person
        using var key = app.ClientAs(admin with { PersonId = null, Channel = BizChannel.Key, DisplayName = "Zeiterfassung" });
        using (var nobody = await key.PostJsonAsync(Times, new { projectId = project.Id, hours = 1 }))
        {
            await ClientKit.ProblemAsync(nobody, HttpStatusCode.UnprocessableEntity, "no_person");
        }
    }

    [DatabaseFact]
    public async Task The_stopwatch_and_the_billing_work_through_the_api()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        using var client = app.ClientAs(admin);
        using (var none = await client.GetAsync(new Uri(Timer, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, none.StatusCode);
        }

        using (var started = await client.PostJsonAsync(Timer + "/start", new { projectId = project.Id, description = "Kabel" }))
        {
            Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        }

        app.GoTo(app.Clock.GetUtcNow().AddMinutes(100));
        using (var stopped = await client.PostAsync(new Uri(Timer + "/stop", UriKind.Relative), null))
        {
            Assert.Equal(1.75m, (await stopped.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single().GetProperty("hours").GetDecimal());
        }

        using (var twice = await client.PostAsync(new Uri(Timer + "/stop", UriKind.Relative), null))
        {
            await ClientKit.ProblemAsync(twice, HttpStatusCode.UnprocessableEntity, "timer_not_running");
        }

        var preview = await client.GetJsonAsync<JsonElement>($"{Projects}/{project.Id}/billing/preview?grouping=PerEntry");
        Assert.Equal(157.50m, preview.GetProperty("amount").GetDecimal());
        foreach (var existing in new[] { false, true })
        {
            using var billed = await client.PostAsync(new Uri($"{Projects}/{project.Id}/bill", UriKind.Relative), null);
            Assert.Equal(existing, (await billed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("existing").GetBoolean());
        }

        Assert.Single((await client.GetJsonAsync<JsonElement>($"{Projects}/{project.Id}/billing/runs")).EnumerateArray());
        var week = await client.GetJsonAsync<JsonElement>(Times + "/week");
        Assert.Equal(1.75m, week.GetProperty("hours").GetDecimal());
    }

    [DatabaseFact]
    public async Task With_the_module_off_the_api_says_so()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Projects));
        using var client = app.ClientAs(admin);
        foreach (var url in new[] { $"{Projects}/{project.Id}", Times, Timer })
        {
            using var off = await client.GetAsync(new Uri(url, UriKind.Relative));
            await ClientKit.ProblemAsync(off, HttpStatusCode.NotFound, "module_off");
        }
    }
}
