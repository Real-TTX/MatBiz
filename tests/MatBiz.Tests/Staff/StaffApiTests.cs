using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Staff;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Personnel.StaffKit;

namespace MatBiz.Tests.Personnel;

/// <summary>The API of the module by the rules of every module (K-16): revisions, the module switched off, a key without a person.</summary>
[Collection(AppCollection.Name)]
public sealed class StaffApiTests(BizFactory app)
{
    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict_with_the_current_state()
    {
        var company = await app.CompanyAsync("Personal Konflikt");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var id = Guid.CreateVersion7();

        JsonElement created;
        using (var post = await client.PostJsonAsync($"{Api}/employees", new { id, firstName = "Klara", lastName = "Konflikt", weeklyHours = 30, workdays = "Mon,Tue,Wed,Thu", vacationDays = 25 }))
        {
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            created = await post.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json);
        }

        Assert.Equal((id, "M-0001", "Mon,Tue,Wed,Thu"), (created.GetProperty("id").GetGuid(), created.GetProperty("personnelNumber").GetString(), created.GetProperty("workdays").GetString()));
        using (var again = await client.PostJsonAsync($"{Api}/employees", new { id, lastName = "Nochmal" }))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        var old = created.GetProperty("revision").GetInt64();
        using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/employees/{id}", new { firstName = "Klara", lastName = "Kern", weeklyHours = 30, vacationDays = 25, revision = old }))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var stale = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/employees/{id}", new { lastName = "Alt", revision = old }))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var problem = await DocumentsKit.ProblemAsync(stale);
            Assert.Equal("conflict", problem.GetProperty("code").GetString());
            Assert.Equal("Kern", problem.GetProperty("current").GetProperty("lastName").GetString());
        }

        // the rules answer 422 with their code at their field
        using (var hours = await client.PostJsonAsync($"{Api}/employees", new { lastName = "Viel", weeklyHours = 61 }))
        {
            var problem = await DocumentsKit.ProblemAsync(hours);
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "out_of_range", "WeeklyHours"), (hours.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        using (var exit = await client.PostJsonAsync($"{Api}/employees", new { lastName = "Frueh", entryDate = "2026-05-01", exitDate = "2026-04-30" }))
        {
            Assert.Equal("exit_before_entry", (await DocumentsKit.ProblemAsync(exit)).GetProperty("code").GetString());
        }

        using (var stranger = await client.PostJsonAsync($"{Api}/employees", new { lastName = "Fremd", personId = 987_654_321L }))
        {
            Assert.Equal("not_member", (await DocumentsKit.ProblemAsync(stranger)).GetProperty("code").GetString());
        }
    }

    [DatabaseFact]
    public async Task The_id_of_a_deleted_employee_is_taken()
    {
        var company = await app.CompanyAsync("Personal Id");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var id = Guid.NewGuid();
        using (var created = await client.PostJsonAsync($"{Api}/employees", new { id, lastName = "Einmal" }))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        using (var deleted = await client.DeleteAsync(new Uri($"{Api}/employees/{id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var again = await client.PostJsonAsync($"{Api}/employees", new { id, lastName = "Noch einmal" });
        await Client.ClientKit.ProblemAsync(again, HttpStatusCode.Conflict, "id_taken");
    }

    [DatabaseFact]
    public async Task A_key_without_a_person_cannot_clock_in()
    {
        var company = await app.CompanyAsync("Personal Schluessel");
        var key = TestActors.Admin(company.Id) with { PersonId = null, Channel = BizChannel.Key, DisplayName = "Zeiterfassung" };
        var client = app.ClientAs(key);

        using var clockIn = await client.PostAsync(new Uri($"{Api}/clock/in", UriKind.Relative), null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, clockIn.StatusCode);
        Assert.Equal("no_person", (await DocumentsKit.ProblemAsync(clockIn)).GetProperty("code").GetString());
    }

    [DatabaseFact]
    public async Task With_the_module_off_everything_is_gone_but_the_data()
    {
        var company = await app.CompanyAsync("Personal Aus");
        var (person, actor) = await app.PersonAsync(company);
        var employee = await app.EmployeeAsync(company, "Bleibt", person.PersonId);
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        var features = (await admin.GetJsonAsync<JsonElement>("/api/apps/v1/me")).GetProperty("features").EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.Contains(StaffModule.ClockFeature, features);
        Assert.Contains(StaffModule.PersonnelFeature, features);

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Staff));

        using (var api = await admin.GetAsync(new Uri($"{Api}/employees/{employee.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
            Assert.Equal("module_off", (await DocumentsKit.ProblemAsync(api)).GetProperty("code").GetString());
        }

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(new Uri("/staff", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.ClientAs(actor).GetAsync(new Uri("/staff/Employees", UriKind.Relative))).StatusCode);
        var off = (await admin.GetJsonAsync<JsonElement>("/api/apps/v1/me")).GetProperty("features").EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.DoesNotContain(StaffModule.ClockFeature, off);
        var home = await admin.TextAsync("/");
        Assert.DoesNotContain("href=\"/staff", home, StringComparison.Ordinal);

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Staff, withRequirements: true));
        var back = await admin.GetJsonAsync<JsonElement>($"{Api}/employees/{employee.Id}");
        Assert.Equal("Bleibt", back.GetProperty("lastName").GetString());
    }
}
