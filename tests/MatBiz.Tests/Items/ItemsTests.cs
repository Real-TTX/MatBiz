using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Items.Data;
using MatBiz.Kernel.Data;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Items;

/// <summary>
/// The module items against a real PostgreSQL (port of generation 2's <c>ProductsTests</c>): numbers per company and kind, the rules with their
/// fields, the right to purchase prices, categories and events, what a service drops.
/// </summary>
[Collection(ItemsCollection.Name)]
public sealed class ItemsTests(ItemsFactory app)
{
    private const string Api = "/api/apps/v1/items";

    [DatabaseFact]
    public async Task Items_are_numbered_per_company_and_invisible_to_another()
    {
        var (a, _) = await app.CompanyAsync("Artikel A");
        var (b, _) = await app.CompanyAsync("Artikel B");
        var inA = app.ClientAs(TestActors.Person(a.Id, ItemsFactory.Staff));
        var inB = app.ClientAs(TestActors.Person(b.Id, ItemsFactory.Staff));

        var screw = await ItemsFactory.PostAsync(inA, new { name = "Schraube M6", salesPrice = 0.12m, gtin = "4006381333931" });
        Assert.Equal("A-00001", screw.Number);
        Assert.Equal("stueck", screw.Unit);
        Assert.Equal("standard", screw.RateClass);
        Assert.Equal(MatBiz.Domain.PriceMode.Net, screw.PriceMode);
        Assert.True(screw.TracksStock);

        using var foreign = await inB.GetAsync(new Uri($"{Api}/{screw.Id}", UriKind.Relative));
        await foreign.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        Assert.Equal("A-00001", (await ItemsFactory.PostAsync(inB, new { name = "Nur in B" })).Number);
        Assert.Equal("A-00002", (await ItemsFactory.PostAsync(inA, new { name = "Mutter M6" })).Number);
    }

    [DatabaseFact]
    public async Task Goods_and_services_have_their_own_number_ranges()
    {
        var (company, admin) = await app.CompanyAsync("Nummern");
        var client = app.ClientAs(admin);
        Assert.Equal("A-00001", (await ItemsFactory.PostAsync(client, new { name = "Kabel" })).Number);
        Assert.Equal("L-00001", (await ItemsFactory.PostAsync(client, new { name = "Montage", kind = "Service" })).Number);
        Assert.Equal("L-00002", (await ItemsFactory.PostAsync(client, new { name = "Wartung", kind = "Service" })).Number);

        // a number typed by hand is unique in the company, and the range skips it
        Assert.Equal("A-00002", (await ItemsFactory.PostAsync(client, new { name = "Von Hand", number = "A-00002" })).Number);
        using var twice = await client.PostAsJsonAsync(new Uri(Api, UriKind.Relative), new { name = "Doppelt", number = "A-00002" });
        Assert.Equal("Number", (await twice.ProblemAsync(HttpStatusCode.UnprocessableEntity, "number_taken")).GetProperty("field").GetString());
        Assert.Equal("A-00003", (await ItemsFactory.PostAsync(client, new { name = "Weiter" })).Number);

        var peek = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().PeekNumberAsync(ItemKind.Service));
        Assert.Equal("L-00003", peek);
        Assert.NotEqual(0, company.Id);
    }

    [DatabaseFact]
    public async Task A_service_never_tracks_stock()
    {
        var (_, admin) = await app.CompanyAsync("Leistung");
        var client = app.ClientAs(admin);
        var service = await ItemsFactory.PostAsync(client, new { name = "Beratung", kind = "Service", tracksStock = true });
        Assert.False(service.TracksStock);
        Assert.Equal("stunde", service.Unit);

        // a goods item that becomes a service loses it too
        var goods = await ItemsFactory.PostAsync(client, new { name = "Kabel" });
        Assert.True(goods.TracksStock);
        using var put = await client.PutAsJsonAsync(new Uri($"{Api}/{goods.Id}", UriKind.Relative), new { name = "Kabel", kind = "Service", tracksStock = true, revision = goods.Revision }, PageKit.Json);
        Assert.False((await put.Content.ReadFromJsonAsync<ItemDto>(PageKit.Json))!.TracksStock);
    }

    [DatabaseFact]
    public async Task Wrong_input_is_refused_with_the_field_names()
    {
        var (_, admin) = await app.CompanyAsync("Falsch");
        var client = app.ClientAs(admin);
        var cases = new (object Body, string Code, string Field)[]
        {
            (new { name = "" }, "required", "Name"),
            (new { name = "X", salesPrice = -1m }, "negative", "SalesPrice"),
            (new { name = "X", rateClass = "sixteen" }, "unknown_rate_class", "RateClass"),
            (new { name = "X", unit = "Fass" }, "unknown_unit", "Unit"),
            (new { name = "X", gtin = "4006381333932" }, "invalid_gtin", "Gtin"),
            (new { name = "X", customsTariff = "12ab" }, "invalid", "CustomsTariff"),
            (new { name = "X", countryOfOrigin = "Deutschland" }, "invalid", "CountryOfOrigin"),
            (new { name = "X", categoryId = Guid.NewGuid() }, "unknown_category", "CategoryId"),
            (new { name = "X", packagingUnit = 0m }, "invalid", "PackagingUnit"),
        };
        foreach (var (body, code, field) in cases)
        {
            using var response = await client.PostAsJsonAsync(new Uri(Api, UriKind.Relative), body, PageKit.Json);
            var problem = await response.ProblemAsync(HttpStatusCode.UnprocessableEntity, code);
            Assert.Equal(field, problem.GetProperty("field").GetString());
        }

        // what is right is cleaned: customs digits, the country in capitals, the unit by its label
        var fine = await ItemsFactory.PostAsync(client, new { name = "Regal", customsTariff = "9403 2080", countryOfOrigin = "de", unit = "Paket", rateClass = "reduced" });
        Assert.Equal(("94032080", "DE", "paket", "reduced"), (fine.CustomsTariff, fine.CountryOfOrigin, fine.Unit, fine.RateClass));
    }

    [DatabaseFact]
    public async Task The_purchase_price_needs_its_own_right()
    {
        var (company, _) = await app.CompanyAsync("Einkauf");
        var buyer = app.ClientAs(TestActors.Person(company.Id, [.. ItemsFactory.Staff, ItemsModule.PurchasePrices]));
        var seller = app.ClientAs(TestActors.Person(company.Id, ItemsFactory.Staff));

        var created = await ItemsFactory.PostAsync(buyer, new { name = "Kabel 3 m", salesPrice = 10m, purchasePrice = 6m });
        Assert.Equal(6m, created.PurchasePrice);
        Assert.Equal(40.0m, created.Margin);

        var seen = await seller.GetJsonAsync<JsonElement>($"{Api}/{created.Id}");
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("purchasePrice").ValueKind);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("margin").ValueKind);
        var row = (await seller.GetJsonAsync<PageResult<ItemListItem>>(Api)).Items.Single(i => i.Id == created.Id);
        Assert.Null(row.PurchasePrice);
        Assert.Equal(40.0m, (await buyer.GetJsonAsync<PageResult<ItemListItem>>(Api)).Items.Single(i => i.Id == created.Id).Margin);

        // without the right the purchase price can neither be read nor changed: a change of the name keeps it
        using var changed = await seller.PutAsJsonAsync(new Uri($"{Api}/{created.Id}", UriKind.Relative), new { name = "Kabel 3 m schwarz", salesPrice = 11m, purchasePrice = 0m, revision = created.Revision }, PageKit.Json);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var again = await buyer.GetJsonAsync<ItemDto>($"{Api}/{created.Id}");
        Assert.Equal((6m, "Kabel 3 m schwarz"), (again.PurchasePrice, again.Name));

        // the reader of other modules: the same rule
        var reader = await app.AsAsync(TestActors.Person(company.Id, ItemsModule.Read), sp => sp.GetRequiredService<IItemReader>().FindAsync(created.Id));
        Assert.Null(reader!.PurchasePrice);
    }

    [DatabaseFact]
    public async Task Categories_filter_the_list_and_deleting_one_keeps_the_items()
    {
        var (company, admin) = await app.CompanyAsync("Kategorien");
        var client = app.ClientAs(admin);
        var tools = await client.PostJsonAsync<object, CategoryDto>($"{Api}/categories", new { name = "Werkzeug" });
        using (var twice = await client.PostAsJsonAsync(new Uri($"{Api}/categories", UriKind.Relative), new { name = "Werkzeug" }))
        {
            await twice.ProblemAsync(HttpStatusCode.Conflict, "name_taken");
        }

        var hammers = await client.PostJsonAsync<object, CategoryDto>($"{Api}/categories", new { name = "Hammer", parentId = tools.Id });
        Assert.Equal((tools.Id, 1), (hammers.ParentId, hammers.Depth));

        // the same name at another place is fine; a category never below itself
        await client.PostJsonAsync<object, CategoryDto>($"{Api}/categories", new { name = "Hammer" });
        using (var loop = await client.PutAsJsonAsync(new Uri($"{Api}/categories/{tools.Id}", UriKind.Relative), new { name = "Werkzeug", parentId = hammers.Id }))
        {
            await loop.ProblemAsync(HttpStatusCode.UnprocessableEntity, "below_itself");
        }

        var hammer = await ItemsFactory.PostAsync(client, new { name = "Hammer 500 g", categoryId = hammers.Id });
        var saw = await ItemsFactory.PostAsync(client, new { name = "Säge", categoryId = tools.Id });
        await ItemsFactory.PostAsync(client, new { name = "Beratung", kind = "Service" });

        var inTools = await client.GetJsonAsync<PageResult<ItemListItem>>($"{Api}?category={tools.Id}");
        Assert.Equal(["Hammer 500 g", "Säge"], inTools.Items.Select(i => i.Name).Order());
        var inHammers = await client.GetJsonAsync<PageResult<ItemListItem>>($"{Api}?category={hammers.Id}");
        Assert.Equal("Hammer", Assert.Single(inHammers.Items).Category);
        Assert.Equal(1, (await client.GetJsonAsync<PageResult<ItemListItem>>($"{Api}?kind=service")).Matching);

        using (var gone = await client.DeleteAsync(new Uri($"{Api}/categories/{hammers.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, gone.StatusCode);
        }

        var kept = await client.GetJsonAsync<ItemDto>($"{Api}/{hammer.Id}");
        Assert.Null(kept.CategoryId);

        using (var deleted = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, new Uri($"{Api}/{saw.Id}", UriKind.Relative))))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var events = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemsDbContext>().OutboxMessage.Where(m => m.CompanyId == company.Id).Select(m => m.Type).ToListAsync());
        Assert.Contains(ItemsModule.CreatedEvent, events);
        Assert.Contains(ItemsModule.UpdatedEvent, events);
        Assert.Contains(ItemsModule.DeletedEvent, events);

        // the event carries no price
        var payload = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemsDbContext>().OutboxMessage.Where(m => m.CompanyId == company.Id).Select(m => m.Payload).FirstAsync());
        Assert.DoesNotContain("rice", payload, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Deleting_a_category_whose_child_has_a_taken_name_says_so()
    {
        var (_, admin) = await app.CompanyAsync("Kategorien Namen");
        var client = app.ClientAs(admin);
        Task<CategoryDto> CategoryAsync(string name, Guid? parentId = null) => client.PostJsonAsync<object, CategoryDto>($"{Api}/categories", new { name, parentId });
        await CategoryAsync("Kabel");
        var extras = await CategoryAsync("Zubehör");
        var below = await CategoryAsync("Kabel", extras.Id);
        using (var refused = await client.DeleteAsync(new Uri($"{Api}/categories/{extras.Id}", UriKind.Relative)))
        {
            var problem = await refused.ProblemAsync(HttpStatusCode.Conflict, "name_taken");
            Assert.Contains("Kabel", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        }

        var tree = await client.GetJsonAsync<List<CategoryDto>>($"{Api}/categories");
        Assert.Equal(["Kabel", "Kabel", "Zubehör"], tree.Select(c => c.Name).Order(StringComparer.Ordinal));
        Assert.Equal(extras.Id, tree.Single(c => c.Id == below.Id).ParentId);

        // the name that goes with the category is free for its child
        using (var renamed = await client.PutAsJsonAsync(new Uri($"{Api}/categories/{below.Id}", UriKind.Relative), new { name = "Zubehör", parentId = extras.Id }))
        {
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        }

        using (var gone = await client.DeleteAsync(new Uri($"{Api}/categories/{extras.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, gone.StatusCode);
        }

        tree = await client.GetJsonAsync<List<CategoryDto>>($"{Api}/categories");
        Assert.Null(tree.Single(c => c.Id == below.Id).ParentId);
        Assert.Equal(2, tree.Count);
    }

    [DatabaseFact]
    public async Task A_child_of_a_deleted_category_moves_up_one_level_though_a_root_has_its_name()
    {
        var (_, admin) = await app.CompanyAsync("Kategorien Ebenen");
        var client = app.ClientAs(admin);
        var root = await CategoryAsync(client, "Kabel");
        var extras = await CategoryAsync(client, "Zubehör");
        var electric = await CategoryAsync(client, "Elektro", extras.Id);
        var below = await CategoryAsync(client, "Kabel", electric.Id);

        await DeleteCategoryAsync(client, electric.Id);

        var tree = await client.GetJsonAsync<List<CategoryDto>>($"{Api}/categories");
        Assert.Equal(3, tree.Count);
        Assert.Equal(extras.Id, tree.Single(c => c.Id == below.Id).ParentId);
        Assert.Null(tree.Single(c => c.Id == root.Id).ParentId);
    }

    [DatabaseFact]
    public async Task A_child_older_than_its_deleted_category_takes_the_name_over()
    {
        var (_, admin) = await app.CompanyAsync("Kategorien Reihenfolge");
        var client = app.ClientAs(admin);
        var child = await CategoryAsync(client, "Dosen");
        var extras = await CategoryAsync(client, "Zubehör");
        using (var moved = await client.PutAsJsonAsync(new Uri($"{Api}/categories/{child.Id}", UriKind.Relative), new { name = "Zubehör", parentId = extras.Id }))
        {
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        }

        await DeleteCategoryAsync(client, extras.Id);

        var left = Assert.Single(await client.GetJsonAsync<List<CategoryDto>>($"{Api}/categories"));
        Assert.Equal((child.Id, "Zubehör", null), (left.Id, left.Name, left.ParentId));
    }

    private static Task<CategoryDto> CategoryAsync(HttpClient client, string name, Guid? parentId = null) =>
        client.PostJsonAsync<object, CategoryDto>($"{Api}/categories", new { name, parentId });

    private static async Task DeleteCategoryAsync(HttpClient client, Guid id)
    {
        using var gone = await client.DeleteAsync(new Uri($"{Api}/categories/{id}", UriKind.Relative));
        Assert.True(gone.StatusCode == HttpStatusCode.NoContent, $"DELETE category answered {(int)gone.StatusCode}: {await gone.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public void A_circle_of_categories_still_shows_every_one()
    {
        CategoryRow[] rows = [new(1, Guid.NewGuid(), 2, "A", 0), new(2, Guid.NewGuid(), 1, "B", 0), new(3, Guid.NewGuid(), 1, "C", 0)];
        Assert.Equal([("A", 0), ("B", 1), ("C", 1)], CategoryTree.Order(rows).Select(r => (r.Row.Name, r.Depth)));
    }

    [DatabaseFact]
    public async Task Two_moves_at_once_make_no_circle_of_categories()
    {
        var (_, admin) = await app.CompanyAsync("Kategorien Kreis");
        for (var round = 0; round < 5; round++)
        {
            var name = round;
            var a = await SaveAsync(new CategoryInput(null, "A" + name));
            var b = await SaveAsync(new CategoryInput(null, "B" + name));

            var results = await Task.WhenAll(
                CodeOfAsync(() => SaveAsync(new CategoryInput(a.Id, "A" + name, ParentId: b.Id))),
                CodeOfAsync(() => SaveAsync(new CategoryInput(b.Id, "B" + name, ParentId: a.Id))));

            Assert.Equal(["below_itself", null], results.OrderByDescending(r => r, StringComparer.Ordinal));
        }

        Task<CategoryDto> SaveAsync(CategoryInput input) => app.AsAsync(admin, sp => sp.GetRequiredService<CategoryService>().SaveAsync(input));

        static async Task<string?> CodeOfAsync(Func<Task> action)
        {
            try
            {
                await action();
                return null;
            }
            catch (BizException ex)
            {
                return ex.Code;
            }
        }
    }

    [DatabaseFact]
    public async Task The_id_of_a_deleted_item_is_taken()
    {
        var (_, admin) = await app.CompanyAsync("Artikel Id");
        var client = app.ClientAs(admin);
        var id = Guid.NewGuid();
        await ItemsFactory.PostAsync(client, new { id, name = "Einmal" });
        using (var deleted = await client.DeleteAsync(new Uri($"{Api}/{id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var again = await client.PostAsJsonAsync(new Uri(Api, UriKind.Relative), new { id, name = "Noch einmal" });
        await again.ProblemAsync(HttpStatusCode.Conflict, "id_taken");
    }

    [DatabaseFact]
    public async Task Gtin_and_weight_are_dropped_for_services()
    {
        var (_, admin) = await app.CompanyAsync("Dienst");
        var created = await ItemsFactory.PostAsync(app.ClientAs(admin), new { name = "Wartung", kind = "Service", unit = "stunde", gtin = "4006381333931", weightKg = 2m, lengthCm = 10m, customsTariff = "94032080" });
        Assert.Null(created.Gtin);
        Assert.Null(created.WeightKg);
        Assert.Null(created.LengthCm);
        Assert.Null(created.CustomsTariff);
    }
}
