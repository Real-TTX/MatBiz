using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Items;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Items;

/// <summary>The API of items by the rules of every module (K-16): revisions, rights, a module that is off, the stream of changes, ids of the client.</summary>
[Collection(ItemsCollection.Name)]
public sealed class ItemsApiTests(ItemsFactory app)
{
    private const string Api = "/api/apps/v1/items";

    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict_with_the_current_item()
    {
        var (_, admin) = await app.CompanyAsync("Revision");
        var client = app.ClientAs(admin);
        var item = await ItemsFactory.PostAsync(client, new { name = "Kabel" });
        using (var first = await client.PutAsJsonAsync(new Uri($"{Api}/{item.Id}", UriKind.Relative), new { name = "Kabel 2", revision = item.Revision }))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using (var stale = await client.PutAsJsonAsync(new Uri($"{Api}/{item.Id}", UriKind.Relative), new { name = "Kabel 3", revision = item.Revision }))
        {
            var problem = await stale.ProblemAsync(HttpStatusCode.Conflict, "conflict");
            Assert.Equal("Kabel 2", problem.GetProperty("current").GetProperty("name").GetString());
        }

        using (var delete = new HttpRequestMessage(HttpMethod.Delete, new Uri($"{Api}/{item.Id}", UriKind.Relative)) { Content = JsonContent.Create(new { revision = item.Revision }) })
        using (var staleDelete = await client.SendAsync(delete))
        {
            await staleDelete.ProblemAsync(HttpStatusCode.Conflict, "conflict");
        }

        // the id a client chose: a second POST answers the item that exists
        var chosen = Guid.NewGuid();
        using var created = await client.PostAsJsonAsync(new Uri(Api, UriKind.Relative), new { id = chosen, name = "Gewählt" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var again = await client.PostAsJsonAsync(new Uri(Api, UriKind.Relative), new { id = chosen, name = "Gewählt" });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal((await created.Content.ReadFromJsonAsync<ItemDto>(PageKit.Json))!.Number, (await again.Content.ReadFromJsonAsync<ItemDto>(PageKit.Json))!.Number);
    }

    [DatabaseFact]
    public async Task Without_the_right_the_api_answers_403()
    {
        var (company, admin) = await app.CompanyAsync("Rechte");
        var item = await ItemsFactory.PostAsync(app.ClientAs(admin), new { name = "Kabel" });
        var reader = app.ClientAs(TestActors.Person(company.Id, ItemsModule.Read));
        var nobody = app.ClientAs(TestActors.Person(company.Id));

        using (var list = await nobody.GetAsync(new Uri(Api, UriKind.Relative)))
        {
            await list.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        Assert.Equal("Kabel", (await reader.GetJsonAsync<ItemDto>($"{Api}/{item.Id}")).Name);
        foreach (var write in new[]
                 {
                     reader.PostAsJsonAsync(new Uri(Api, UriKind.Relative), new { name = "X" }),
                     reader.PutAsJsonAsync(new Uri($"{Api}/{item.Id}", UriKind.Relative), new { name = "X" }),
                     reader.PostAsJsonAsync(new Uri($"{Api}/{item.Id}/prices", UriKind.Relative), new { price = 1m }),
                     reader.PostAsJsonAsync(new Uri($"{Api}/categories", UriKind.Relative), new { name = "X" }),
                     reader.DeleteAsync(new Uri($"{Api}/{item.Id}", UriKind.Relative)),
                 })
        {
            using var response = await write;
            await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }
    }

    [DatabaseFact]
    public async Task A_module_that_is_off_answers_404_module_off()
    {
        var (_, admin) = await app.CompanyAsync("Modul aus");
        var client = app.ClientAs(admin);
        var item = await ItemsFactory.PostAsync(client, new { name = "Kabel" });
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Items));
        using (var off = await client.GetAsync(new Uri($"{Api}/{item.Id}", UriKind.Relative)))
        {
            await off.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.ModuleOff);
        }

        using (var page = await client.GetAsync(new Uri("/items", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Items, withRequirements: false));
        Assert.Equal("Kabel", (await client.GetJsonAsync<ItemDto>($"{Api}/{item.Id}")).Name);
    }

    [DatabaseFact]
    public async Task Get_changes_names_the_item()
    {
        var (_, admin) = await app.CompanyAsync("Änderungen");
        var client = app.ClientAs(admin);
        var item = await ItemsFactory.PostAsync(client, new { name = "Kabel", salesPrice = 68m });
        var changes = (await client.JsonAsync(ClientKit.Api + "changes")).Deserialize<ChangesDto>(PageKit.Json)!;
        var entry = Assert.Single(changes.Changes, c => c.Type == ItemsModule.ItemType && c.Id == item.Id);
        Assert.Equal((ModuleIds.Items, false), (entry.Module, entry.Deleted));
        Assert.Equal("Kabel", entry.Record!.Value.GetProperty("name").GetString());
        Assert.Equal(item.Number, entry.Record.Value.GetProperty("number").GetString());
    }
}
