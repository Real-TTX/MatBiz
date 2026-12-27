using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Domain.Service;
using MatBiz.Service;
using MatBiz.Tests.Client;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Service;

/// <summary>The API of the module (E-09): revisions, rights, the module switched off.</summary>
[Collection(ServiceCollection.Name)]
public sealed class ServiceApiTests(ServiceFactory app)
{
    private const string Assets = ServiceFactory.ServiceApi + "assets";

    private const string Orders = ServiceFactory.ServiceApi + "orders";

    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict_with_the_current_state()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        using var client = app.ClientAs(admin);
        foreach (var (url, field) in new[] { (Assets, "name"), (Orders, "title") })
        {
            var id = Guid.CreateVersion7();
            long revision;
            using (var post = await client.PostJsonAsync(url, new Dictionary<string, object> { ["id"] = id, [field] = "Eins" }))
            {
                Assert.Equal(HttpStatusCode.Created, post.StatusCode);
                revision = (await post.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt64();
            }

            using (var again = await client.PostJsonAsync(url, new Dictionary<string, object> { ["id"] = id, [field] = "Noch einmal" }))
            {
                Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            }

            using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{url}/{id}", new Dictionary<string, object> { [field] = "Zwei", ["revision"] = revision }))
            {
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            }

            using var stale = await client.SendJsonAsync(HttpMethod.Put, $"{url}/{id}", new Dictionary<string, object> { [field] = "Alt", ["revision"] = revision });
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("Zwei", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("current").GetProperty(field).GetString());
        }
    }

    [DatabaseFact]
    public async Task A_status_and_a_bill_with_an_old_revision_do_nothing()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var order = await app.OrderAsync(admin);
        await app.HoursAsync(admin, order, 1m);
        await app.ChangeAsync(admin, order, o => o with { Title = "Anders" });
        using var client = app.ClientAs(admin);
        using (var stale = await client.PostJsonAsync($"{Orders}/{order.Id}/status", new { status = "Done", resolution = "Fertig", revision = order.Revision }))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Fertig");
        using (var stale = await client.PostJsonAsync($"{Orders}/{order.Id}/bill", new { revision = order.Revision }))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        foreach (var existing in new[] { false, true })
        {
            using var billed = await client.PostJsonAsync($"{Orders}/{order.Id}/bill", new { });
            Assert.Equal(existing, (await billed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("existing").GetBoolean());
        }
    }

    [DatabaseFact]
    public async Task Without_the_right_nothing_changes()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var order = await app.OrderAsync(admin);
        var asset = await app.AssetAsync(admin);
        using var reader = app.ClientAs(TestActors.Person(company, ServiceModule.Read));
        Assert.Equal(order.Number, (await reader.GetJsonAsync<JsonElement>($"{Orders}/{order.Id}")).GetProperty("number").GetString());
        await RefusedAsync(reader, HttpMethod.Put, $"{Orders}/{order.Id}", new { title = "Fremd" });
        await RefusedAsync(reader, HttpMethod.Post, $"{Orders}/{order.Id}/items", new { kind = "Labor", quantity = 1 });
        await RefusedAsync(reader, HttpMethod.Post, $"{Orders}/{order.Id}/bill", new { });
        await RefusedAsync(reader, HttpMethod.Post, $"{Assets}/{asset.Id}/plan-maintenance", new { });

        // a technician changes orders, not the intervals of the maintenance
        using var technician = app.ClientAs(TestActors.Person(company, ServiceModule.Read, ServiceModule.Write));
        await RefusedAsync(technician, HttpMethod.Put, $"{Assets}/{asset.Id}", new { name = "Fremd" });
        using (var planned = await technician.PostJsonAsync($"{Assets}/{asset.Id}/plan-maintenance", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, planned.StatusCode);
        }

        using var stranger = app.ClientAs(TestActors.Person(company, "contacts.read"));
        using var hidden = await stranger.GetAsync(new Uri(Orders, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);

        static async Task RefusedAsync(HttpClient client, HttpMethod method, string url, object body)
        {
            using var response = await client.SendJsonAsync(method, url, body);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task With_the_module_off_the_api_says_so()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var order = await app.OrderAsync(admin);
        await app.SwitchAsync(company, ModuleIds.Service, false);
        using var client = app.ClientAs(admin);
        foreach (var url in new[] { $"{Orders}/{order.Id}", Orders, Assets })
        {
            using var off = await client.GetAsync(new Uri(url, UriKind.Relative));
            await ClientKit.ProblemAsync(off, HttpStatusCode.NotFound, "module_off");
        }
    }
}
