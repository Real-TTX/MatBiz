using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Tests.Companies;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rights;

/// <summary>The check of rights at one place (K-04): the guard for pages and endpoints, <c>Demand</c> in the services.</summary>
[Collection(AppCollection.Name)]
public sealed class GuardTests(BizFactory app)
{
    [DatabaseFact]
    public async Task Without_the_right_a_page_and_an_endpoint_answer_403_and_a_module_that_is_off_404()
    {
        var company = await app.CreateCompanyAsync("Waechter " + CompanyTests.Tag());
        var without = app.ClientAs(TestActors.Person(company.Id));
        var with = app.ClientAs(TestActors.Person(company.Id, SampleModule.NotesRead));

        // without the right: the page says so in one sentence with a way back, the API answers problem details
        using (var page = await without.GetAsync(new Uri("/sample", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
            var html = await page.Content.ReadAsStringAsync();
            Assert.Contains("id=\"forbidden\"", html, StringComparison.Ordinal);
            Assert.Contains("Kein Zugriff", html, StringComparison.Ordinal);
            Assert.Contains("href=\"/\"", html, StringComparison.Ordinal);
        }

        using (var api = await without.GetAsync(new Uri("/api/apps/v1/sample/notes", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, api.StatusCode);
            var problem = await api.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(("forbidden", SampleModule.NotesRead), (problem.GetProperty("code").GetString(), problem.GetProperty("right").GetString()));
        }

        // with it: both answer
        await with.AssertPageAsync("/sample");
        Assert.Empty((await with.GetJsonAsync<PageResult<SampleNoteDto>>("/api/apps/v1/sample/notes")).Items);

        // nobody goes to the sign-in, the API answers 401
        var nobody = app.NewClient();
        using (var page = await nobody.GetAsync(new Uri("/sample?x=1", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
            Assert.Equal("/Account/Login?returnUrl=%2Fsample%3Fx%3D1", page.Headers.Location?.OriginalString);
        }

        using (var api = await nobody.GetAsync(new Uri("/api/apps/v1/sample/notes", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
        }

        // a module that is off: 404 before any right is asked
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sample));
        foreach (var client in new[] { without, with })
        {
            using var page = await client.GetAsync(new Uri("/sample", UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
            using var api = await client.GetAsync(new Uri("/api/apps/v1/sample/notes", UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
            Assert.Equal("module_off", (await api.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        // the kernel's pages name their right too
        using (var master = await without.GetAsync(new Uri("/Company", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, master.StatusCode);
        }

        using (var people = await without.GetAsync(new Uri("/Company/People", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, people.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task A_write_handler_demands_its_right()
    {
        var company = await app.CreateCompanyAsync("Schreiben " + CompanyTests.Tag());
        var reader = TestActors.Person(company.Id, SampleModule.NotesRead);
        var writer = TestActors.Person(company.Id, SampleModule.NotesRead, SampleModule.NotesWrite);

        // the page of a note shares its endpoint with its form: reading is enough to see it, the service demands the right to write
        var browser = app.ClientAs(reader);
        using (var refused = await browser.PostFormAsync("/sample/Edit", new Dictionary<string, string> { ["Title"] = "Geheim" }))
        {
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("Dazu fehlt dir in dieser Firma das Recht.", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Empty(await app.AsAsync(reader, sp => sp.GetRequiredService<SampleService>().ListAsync()));
        var ex = await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(reader, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Geheim", null), null)));
        Assert.Equal(BizActor.ForbiddenCode, ex.Code);

        // with the right it saves
        using (var saved = await app.ClientAs(writer).PostFormAsync("/sample/Edit", new Dictionary<string, string> { ["Title"] = "Offen" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var note = Assert.Single(await app.AsAsync(reader, sp => sp.GetRequiredService<SampleService>().ListAsync()));
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(reader, sp => sp.GetRequiredService<SampleService>().DeleteAsync(note.Id)))).Code);

        // the actor's Demand is the one check
        Assert.Throws<BizException>(() => reader.Demand(SampleModule.NotesWrite));
        writer.Demand(SampleModule.NotesWrite);
        TestActors.Admin(company.Id).Demand("anything.at.all");
    }
}
