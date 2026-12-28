using System.Net;
using System.Net.Http.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Pricelists.PricelistKit;

namespace MatBiz.Tests.Pricelists;

/// <summary>The API of the price lists, credit limits and bins (E-15).</summary>
[Collection(PaymentsCollection.Name)]
public sealed class PricelistsApiTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_list_with_its_prices_goes_the_whole_way()
    {
        var admin = await app.WholesaleAsync(stock: true);
        var (contact, item) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Kabel", 10m));
        using var client = app.ClientAs(admin);
        var list = await client.PostJsonAsync<PriceListInput, PriceListDto>(ListApi + "lists", new PriceListInput { Code = "API", Name = "Ueber die API" });
        var line = await client.PostJsonAsync<PriceListLineInput, PriceListLineDto>($"{ListApi}lists/{list.Id}/lines", new PriceListLineInput { ItemId = item, Price = 8m });
        await client.PostJsonAsync<PriceListAssignmentInput, PriceListAssignmentDto>($"{ListApi}lists/{list.Id}/assignments", new PriceListAssignmentInput { ContactId = contact });

        // the quote names price and source
        var quote = await client.GetJsonAsync<PriceQuoteDto>($"{ListApi}quote?contactId={contact}&itemId={item}&quantity=2");
        Assert.Equal((8m, "pricelists.list", "Preisliste Ueber die API", (Guid?)list.Id, 10m), (quote.Price, quote.Source, quote.Label, quote.PriceListId, quote.ItemPrice));
        Assert.Equal(9.52m, (await client.GetJsonAsync<PriceQuoteDto>($"{ListApi}quote?contactId={contact}&itemId={item}&priceMode=Gross")).Price);
        Assert.Single(await client.GetJsonAsync<List<ContactPriceListDto>>($"{ListApi}contacts/{contact}/lists"));

        // an old revision is a conflict, a refusal names its code
        using (var stale = await client.PutAsJsonAsync($"{ListApi}lists/{list.Id}", new PriceListInput { Code = "API", Name = "x", Revision = 0 }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        using (var twice = await client.PostJsonAsync($"{ListApi}lists/{list.Id}/lines", new PriceListLineInput { ItemId = item, Price = 7m }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, twice.StatusCode);
            Assert.Contains("price_exists", await twice.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        using (var unknown = await client.GetAsync(new Uri($"{ListApi}lists/{Guid.NewGuid()}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        // credit and bins
        using (var saved = await client.PutAsJsonAsync($"{ListApi}credit/{contact}", new CreditInput { CreditLimit = 100m, Revision = 0 }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }

        using (var stale = await client.PutAsJsonAsync($"{ListApi}credit/{contact}", new CreditInput { CreditLimit = 200m, Revision = 0 }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        Assert.Equal(100m, (await client.GetJsonAsync<CreditStateDto>($"{ListApi}credit/{contact}")).Limit);
        var place = (await client.GetJsonAsync<List<ItemBinDto>>($"{ListApi}items/{item}/bins"))[0];
        var bin = await client.PostJsonAsync<BinInput, BinDto>(ListApi + "bins", new BinInput { LocationId = place.LocationId, Code = "A-1" });
        using (var put = await client.PutAsJsonAsync($"{ListApi}items/{item}/bins/{place.LocationId}", new ItemBinInput { BinId = bin.Id, Revision = 0 }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var used = await client.DeleteAsync(new Uri($"{ListApi}bins/{bin.Id}", UriKind.Relative)))
        {
            Assert.Contains("bin_in_use", await used.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        using (var removed = await client.DeleteAsync(new Uri($"{ListApi}lists/{list.Id}/lines/{line.Id}?revision={line.Revision}", UriKind.Relative)))
        {
            Assert.True(removed.IsSuccessStatusCode);
        }

        Assert.Equal(10m, (await client.GetJsonAsync<PriceQuoteDto>($"{ListApi}quote?contactId={contact}&itemId={item}")).Price);
    }

    [DatabaseFact]
    public async Task Without_the_right_403_with_the_module_off_404_and_other_companies_nothing()
    {
        var admin = await app.WholesaleAsync();
        var (contact, item) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Kabel", 10m));
        var list = await app.PriceListAsync(admin, "X", prices: (item, 8m));
        await app.LimitAsync(admin, contact, 100m);
        using var reader = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, PricelistRights.Read, "contacts.read", "items.read"));
        using var nobody = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, "contacts.read", "items.read"));
        using var stranger = app.ClientAs(await app.WholesaleAsync());
        using (var read = await reader.GetAsync(Uri($"lists/{list.Id}")))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        foreach (var path in new[] { "credit", $"credit/{contact}" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(reader, path));
        }

        foreach (var path in new[] { "lists", $"lists/{list.Id}", $"lists/{list.Id}/lines", $"lists/{list.Id}/assignments", $"contacts/{contact}/lists", $"quote?contactId={contact}&itemId={item}", "credit" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(nobody, path));
        }

        using (var write = await reader.PostJsonAsync(ListApi + "lists", new PriceListInput { Code = "Y", Name = "Y" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        }

        foreach (var path in new[] { $"lists/{list.Id}", $"lists/{list.Id}/lines", $"credit/{contact}", $"quote?contactId={contact}&itemId={item}" })
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(stranger, path));
        }

        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Pricelists, async () =>
        {
            using var boss = app.ClientAs(admin);
            using var off = await boss.GetAsync(Uri("lists"));
            Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
            Assert.Contains("module_off", await off.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        });

        static Uri Uri(string path) => new(ListApi + path, UriKind.Relative);

        static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path)
        {
            using var answer = await client.GetAsync(Uri(path));
            return answer.StatusCode;
        }
    }

    [DatabaseFact]
    public async Task The_editor_of_the_api_and_the_desktop_client_gets_the_price_of_the_list()
    {
        var admin = await app.WholesaleAsync();
        var (contact, item) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Kabel", 10m));
        await app.ForContactAsync(admin, (await app.PriceListAsync(admin, "D", prices: (item, 8m))).Id, contact);
        using var client = app.ClientAs(admin);
        var input = await client.PostJsonAsync<Contracts.Documents.PrepareInput, Contracts.Documents.DocumentInput>("/api/apps/v1/sales/quotes/prepare", new Contracts.Documents.PrepareInput(contact));
        var line = await client.PostJsonAsync<Contracts.Documents.LineRequest, Contracts.Documents.DocumentLineInput>("/api/apps/v1/sales/quotes/line", new Contracts.Documents.LineRequest(input, item, 1m));
        Assert.Equal((8m, "Preisliste Liste D"), (line.UnitPrice, line.PriceSource));

        // the name of a list is only for whoever may read price lists: the price is the same
        var seller = TestActors.Person(admin.CompanyId!.Value, "contacts.read", "items.read", "sales.quotes.read", "sales.quotes.write");
        var plain = await app.LineOfAsync(seller, contact, item);
        Assert.Equal((8m, "Vereinbarter Preis"), (plain.UnitPrice, plain.PriceSource));
    }
}
