using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contacts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Contacts;

/// <summary>The API of contacts by the rules of every module (K-16): revision and 409, rights, a module that is off, the change stream, a chosen id.</summary>
[Collection(AppCollection.Name)]
public sealed class ContactsApiTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_put_with_an_old_revision_answers_409_with_the_current_state()
    {
        var company = await app.CreateCompanyAsync("Revision " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var created = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Erst", isCustomer = true });
        Assert.Equal(1, created.Revision);

        using (var changed = await client.PutJsonAsync($"{ContactKit.Api}/{created.Id}", new { name = "Zweit", isCustomer = true, revision = 1 }))
        {
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            Assert.Equal(2, (await changed.Content.ReadFromJsonAsync<ContactDto>(PageKit.Json))!.Revision);
        }

        using var stale = await client.PutJsonAsync($"{ContactKit.Api}/{created.Id}", new { name = "Dritt", revision = 1 });
        var problem = await stale.ProblemAsync(HttpStatusCode.Conflict, ApiCodes.Conflict);
        Assert.Equal(2, problem.GetProperty("currentRevision").GetInt64());
        Assert.Equal("Zweit", problem.GetProperty("current").GetProperty("name").GetString());
        Assert.Equal("Zweit", (await client.GetJsonAsync<ContactDto>($"{ContactKit.Api}/{created.Id}")).Name);

        // a create sent again with the id the client chose answers the record that exists
        var id = Guid.NewGuid();
        using (var first = await client.PostJsonAsync(ContactKit.Api, new { id, name = "Mit eigener Id" }))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        using (var again = await client.PostJsonAsync(ContactKit.Api, new { id, name = "Mit eigener Id" }))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            Assert.Equal(id, (await again.Content.ReadFromJsonAsync<ContactDto>(PageKit.Json))!.Id);
        }

        // a rule answers 422 with its code and field
        using var invalid = await client.PostJsonAsync(ContactKit.Api, new { name = "Falsch", email = "kein-mail" });
        var rule = await invalid.ProblemAsync(HttpStatusCode.UnprocessableEntity, "invalid");
        Assert.Equal("Email", rule.GetProperty("field").GetString());
    }

    [DatabaseFact]
    public async Task A_missing_tag_is_left_out()
    {
        var company = await app.CreateCompanyAsync("Marken " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        using var created = await client.PostJsonAsync(ContactKit.Api, new { kind = "Company", name = "Null-Tag GmbH", tags = new[] { null, " vip " } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(["vip"], (await created.Content.ReadFromJsonAsync<ContactDto>(PageKit.Json))!.Tags);
    }

    [DatabaseFact]
    public async Task The_id_of_a_deleted_contact_is_taken()
    {
        var company = await app.CreateCompanyAsync("Kontakt Id " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var id = Guid.NewGuid();
        await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { id, name = "Einmal" });
        using (var deleted = await client.DeleteAsync(new Uri($"{ContactKit.Api}/{id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        // also with a number of one's own: the id is taken, not the number
        foreach (var number in new[] { null, "X-77" })
        {
            using var again = await client.PostJsonAsync(ContactKit.Api, new { id, name = "Noch einmal", number });
            var problem = await again.ProblemAsync(HttpStatusCode.Conflict, "id_taken");
            Assert.Equal("Id", problem.GetProperty("field").GetString());
        }
    }

    [DatabaseFact]
    public async Task Without_the_right_403_and_with_the_module_off_404_module_off()
    {
        var company = await app.CreateCompanyAsync("Rechte " + ContactKit.Tag());
        var reader = app.ClientAs(TestActors.Person(company.Id, ContactsModule.Read));
        var nobody = app.ClientAs(TestActors.Person(company.Id));

        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(new Uri(ContactKit.Api, UriKind.Relative))).StatusCode);
        using (var write = await reader.PostJsonAsync(ContactKit.Api, new { name = "Ohne Recht" }))
        {
            await write.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.Forbidden);
        }

        using (var read = await nobody.GetAsync(new Uri(ContactKit.Api, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        }

        using (var page = await reader.GetAsync(new Uri("/contacts/Edit", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Contacts));
        using var off = await reader.GetAsync(new Uri(ContactKit.Api, UriKind.Relative));
        await off.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.ModuleOff);
        using var offPage = await reader.GetAsync(new Uri("/contacts", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, offPage.StatusCode);
    }

    [DatabaseFact]
    public async Task Get_changes_names_the_changed_contact()
    {
        var company = await app.CreateCompanyAsync("Aenderungen " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var start = (await client.JsonAsync(ClientKit.Api + "changes")).Deserialize<ChangesDto>(PageKit.Json)!;

        var created = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Im Strom", isCustomer = true });
        using (await client.PutJsonAsync($"{ContactKit.Api}/{created.Id}", new { name = "Im Strom geaendert", isCustomer = true, revision = created.Revision }))
        {
        }

        var page = (await client.JsonAsync(ClientKit.Api + "changes?since=" + Uri.EscapeDataString(start.Cursor))).Deserialize<ChangesDto>(PageKit.Json)!;
        var change = Assert.Single(page.Changes, c => c.Id == created.Id);
        Assert.Equal((ContactsModule.ContactType, 2L), (change.Type, change.Revision));
        Assert.Equal("Im Strom geaendert", change.Record!.Value.GetProperty("name").GetString());
    }
}
