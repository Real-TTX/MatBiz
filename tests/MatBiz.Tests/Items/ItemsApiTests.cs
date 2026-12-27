using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Domain;
using MatBiz.Items;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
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
        await app.SwitchOffAsync(admin, ModuleIds.Items);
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

    [DatabaseFact]
    public async Task Who_may_write_items_reads_what_a_new_one_starts_with()
    {
        var (company, admin) = await app.CompanyAsync("Vorgaben");
        var staff = app.ClientAs(TestActors.Person(company.Id, ItemsFactory.Staff));
        Assert.Equal(new ItemDefaultsDto("standard", PriceMode.Net, "stueck", "stunde", UsesPurchasePrices: true), await staff.GetJsonAsync<ItemDefaultsDto>(Api + "/defaults"));

        await SetAsync(admin, (ItemsModule.PriceModeSetting, "Gross"), (ItemsModule.DefaultRateClass, "reduced"), (ItemsModule.UsePurchasePrices, "false"));
        var defaults = await staff.GetJsonAsync<ItemDefaultsDto>(Api + "/defaults");
        Assert.Equal(("reduced", PriceMode.Gross, false), (defaults.RateClass, defaults.PriceMode, defaults.UsesPurchasePrices));

        // the kind is a proposal for a form (B-02): an item sent without one stays goods
        Assert.Equal(ItemKind.Goods, defaults.Kind);
        await SetAsync(admin, (ItemsModule.DefaultKind, "Service"));
        Assert.Equal(ItemKind.Service, (await staff.GetJsonAsync<ItemDefaultsDto>(Api + "/defaults")).Kind);
        Assert.Equal(ItemKind.Goods, (await ItemsFactory.PostAsync(staff, new { name = "Kabel" })).Kind);

        // they are the ones the server takes itself for what nobody chose, and another company keeps its own
        var made = await ItemsFactory.PostAsync(staff, new { name = "Beratung", kind = "Service" });
        Assert.Equal((defaults.RateClass, defaults.PriceMode, defaults.ServiceUnit), (made.RateClass, made.PriceMode, made.Unit));
        var (other, _) = await app.CompanyAsync("Vorgaben anderswo");
        Assert.Equal(PriceMode.Net, (await app.ClientAs(TestActors.Person(other.Id, ItemsFactory.Staff)).GetJsonAsync<ItemDefaultsDto>(Api + "/defaults")).PriceMode);
        using var nobody = await app.ClientAs(TestActors.Person(company.Id)).GetAsync(new Uri(Api + "/defaults", UriKind.Relative));
        await nobody.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }

    [DatabaseFact]
    public async Task Switching_the_purchase_prices_on_again_sends_every_item_anew()
    {
        var (_, admin) = await app.CompanyAsync("Einkaufspreise");
        var client = app.ClientAs(admin);
        var item = await ItemsFactory.PostAsync(client, new { name = "Kabel", purchasePrice = 14.50m });
        var on = await ChangesAsync(client, null);
        await SetAsync(admin, (ItemsModule.UsePurchasePrices, "false"));
        var off = await ChangesAsync(client, on.Cursor);
        Assert.Equal((true, JsonValueKind.Null), (off.Full, PriceIn(off)));
        Assert.False((await ChangesAsync(client, off.Cursor)).Full);

        // the item kept its revision: only the cursor can tell the client
        await SetAsync(admin, (ItemsModule.UsePurchasePrices, "true"));
        var again = await ChangesAsync(client, off.Cursor);
        Assert.Equal((true, JsonValueKind.Number), (again.Full, PriceIn(again)));
        Assert.Equal(item.Revision, again.Changes.Single(c => c.Id == item.Id).Revision);

        JsonValueKind PriceIn(ChangesDto changes) => changes.Changes.Single(c => c.Id == item.Id).Record!.Value.TryGetProperty("purchasePrice", out var price) ? price.ValueKind : JsonValueKind.Null;
    }

    [DatabaseFact]
    public async Task A_price_sent_again_with_its_id_stays_one()
    {
        var (_, admin) = await app.CompanyAsync("Preis einmal");
        var client = app.ClientAs(admin);
        var (item, other) = (await ItemsFactory.PostAsync(client, new { name = "Kabel" }), await ItemsFactory.PostAsync(client, new { name = "Stecker" }));
        var id = Guid.NewGuid();
        using (var first = await PostPriceAsync(item, 10m))
        {
            Assert.Equal((HttpStatusCode.Created, id), (first.StatusCode, (await first.Content.ReadFromJsonAsync<ItemPriceDto>(PageKit.Json))!.Id));
        }

        using (var again = await PostPriceAsync(item, 12m))
        {
            Assert.Equal((HttpStatusCode.OK, 10m), (again.StatusCode, (await again.Content.ReadFromJsonAsync<ItemPriceDto>(PageKit.Json))!.Price));
        }

        Assert.Equal(10m, Assert.Single(await client.GetJsonAsync<List<ItemPriceDto>>($"{Api}/{item.Id}/prices")).Price);

        // the id of a price of another item is taken, and nothing of that price is told
        using var foreign = await PostPriceAsync(other, 5m);
        await foreign.ProblemAsync(HttpStatusCode.Conflict, "id_taken");

        Task<HttpResponseMessage> PostPriceAsync(ItemDto to, decimal price) =>
            client.PostAsJsonAsync(new Uri($"{Api}/{to.Id}/prices", UriKind.Relative), new { id, minQuantity = 10, price });
    }

    private static async Task<ChangesDto> ChangesAsync(HttpClient client, string? since) =>
        (await client.JsonAsync(ClientKit.Api + "changes" + (since is null ? string.Empty : "?since=" + Uri.EscapeDataString(since)))).Deserialize<ChangesDto>(PageKit.Json)!;

    private Task SetAsync(MatBiz.Kernel.Hosting.BizActor admin, params (string Key, string? Value)[] values) =>
        app.AsAsync(admin, sp => sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Items, SettingScope.Company, new SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))));
}
