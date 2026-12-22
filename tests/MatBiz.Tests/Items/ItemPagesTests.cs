using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Audit;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Items;

/// <summary>
/// Pictures, the long description and the pages of items (ports of generation 2's <c>ProductPageTests</c> and <c>ProductDetailsTests</c>): only
/// real pictures up to 5 MB, the order of the list with the first as the main one, the description formatted and safe, every page drawn.
/// </summary>
[Collection(ItemsCollection.Name)]
public sealed class ItemPagesTests(ItemsFactory app)
{
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Fact]
    public void The_description_is_formatted_and_safe()
    {
        var html = ItemText.ToHtml("## Merkmale\n- **robust**\n- *leise*\n\n<script>alert(1)</script>");
        Assert.Equal("<h3>Merkmale</h3><ul><li><strong>robust</strong></li><li><em>leise</em></li></ul><p>&lt;script&gt;alert(1)&lt;/script&gt;</p>", html);
        Assert.Equal(("image/png", "png"), ItemImageService.Sniff(Png));
        Assert.Null(ItemImageService.Sniff("<svg onload=alert(1)>"u8));
        Assert.Null(ItemImageService.Sniff("<!doctype html><html>"u8));
        Assert.Equal(string.Empty, ItemText.ToHtml(null));
    }

    [DatabaseFact]
    public async Task Pictures_follow_the_order_of_the_list_and_the_first_is_the_main_one()
    {
        var (_, admin) = await app.CompanyAsync("Bilder");
        var (item, a, b, c) = await app.AsAsync(admin, async sp =>
        {
            var items = sp.GetRequiredService<ItemService>();
            var images = sp.GetRequiredService<ItemImageService>();
            var item = await items.CreateAsync(new ItemInput { Name = "Tonarm" });
            var a = await images.AddAsync(item.Id, Upload("a.png"), "vorne");
            var b = await images.AddAsync(item.Id, Upload("b.png"), null);
            var c = await images.AddAsync(item.Id, Upload("c"), null);
            return (item, a, b, c);
        });
        Assert.True(a.IsMain);
        Assert.False(b.IsMain);
        Assert.Equal("c.png", c.FileName);

        var order = await app.AsAsync(admin, async sp =>
        {
            var images = sp.GetRequiredService<ItemImageService>();
            await images.ReorderAsync(item.Id, [b.Id, a.Id]);
            return await images.ListAsync(item.Id);
        });

        // b was put first: it leads the list and is the main picture; c, not named, keeps its place behind
        Assert.Equal([b.Id, a.Id, c.Id], order.Select(i => i.Id));
        Assert.Equal(b.Id, Assert.Single(order, i => i.IsMain).Id);
        Assert.Equal(b.FileId, (await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().GetAsync(item.Id)))!.MainImageFileId);

        // removing the main picture makes the next one the main one
        var rest = await app.AsAsync(admin, async sp =>
        {
            var images = sp.GetRequiredService<ItemImageService>();
            await images.RemoveAsync(b.Id);
            return await images.ListAsync(item.Id);
        });
        Assert.Equal([a.Id, c.Id], rest.Select(i => i.Id));
        Assert.True(rest[0].IsMain);

        // the page shows the bytes to whoever may read items, the reader names them for other modules
        var picture = await app.ClientAs(admin).GetAsync(new Uri("/items/Image?id=" + a.Id, UriKind.Relative));
        Assert.Equal("image/png", picture.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await picture.Content.ReadAsByteArrayAsync());
        var forOthers = await app.AsAsync(admin, sp => sp.GetRequiredService<IItemReader>().ImagesAsync(item.Id));
        Assert.Equal(a.Id, forOthers[0].Id);
    }

    [DatabaseFact]
    public async Task Two_first_pictures_at_once_leave_one_main_one()
    {
        var (_, admin) = await app.CompanyAsync("Bilder gleichzeitig");
        for (var round = 0; round < 10; round++)
        {
            var item = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Tonarm " + round }));
            Task<ItemImageDto> AddAsync(string name) => app.AsAsync(admin, sp => sp.GetRequiredService<ItemImageService>().AddAsync(item.Id, Upload(name), null));

            await Task.WhenAll(AddAsync("a.png"), AddAsync("b.png"));

            var images = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemImageService>().ListAsync(item.Id));
            Assert.Equal(2, images.Count);
            Assert.Single(images, i => i.IsMain);
        }
    }

    [DatabaseFact]
    public async Task The_history_shows_no_purchase_price_without_the_right()
    {
        var (company, admin) = await app.CompanyAsync("Verlauf");
        var client = app.ClientAs(admin);
        var amp = await ItemsFactory.PostAsync(client, new { name = "Endstufe", salesPrice = 68m, purchasePrice = 31.37m });
        using (var changed = await client.PutAsJsonAsync(
                   new Uri($"/api/apps/v1/items/{amp.Id}", UriKind.Relative), new { name = "Endstufe E1", salesPrice = 68m, purchasePrice = 28.53m, revision = amp.Revision }))
        {
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        }

        var page = "/items/Details?id=" + amp.Id;
        var record = new RecordRef(ItemsModule.ItemType, amp.Id);
        var api = $"/api/apps/v1/audit/records/{ItemsModule.ItemType}/{amp.Id}";
        foreach (var rights in new string[][] { [ItemsModule.Read], [ItemsModule.Read, KernelRights.AuditRead] })
        {
            var viewer = TestActors.Person(company.Id, rights);
            var seen = await app.ClientAs(viewer).AssertPageAsync(page);
            Assert.DoesNotContain("31,37", seen, StringComparison.Ordinal);
            Assert.DoesNotContain("31.37", seen, StringComparison.Ordinal);
            Assert.DoesNotContain("28.53", seen, StringComparison.Ordinal);
            Assert.DoesNotContain("PurchasePrice", seen, StringComparison.Ordinal);
            var history = await app.AsAsync(viewer, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(record));
            Assert.Contains(history.Items, e => e.Changes.Any(c => c.Field == "Name" && c.New == "Endstufe E1"));
            Assert.DoesNotContain(history.Items, e => e.Changes.Any(c => c.Field == "PurchasePrice"));
        }

        var auditor = await app.ClientAs(TestActors.Person(company.Id, KernelRights.AuditRead)).GetJsonAsync<System.Text.Json.JsonElement>(api);
        Assert.Contains("Endstufe E1", auditor.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("PurchasePrice", auditor.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("28.53", auditor.GetRawText(), StringComparison.Ordinal);

        // with the right to purchase prices the history has both of them
        var buyer = TestActors.Person(company.Id, ItemsModule.Read, ItemsModule.PurchasePrices);
        var whole = await app.AsAsync(buyer, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(record));
        var price = Assert.Single(whole.Items.SelectMany(e => e.Changes), c => c is { Field: "PurchasePrice", Old: not null });
        Assert.StartsWith("31.37", price.Old, StringComparison.Ordinal);
        Assert.StartsWith("28.53", price.New, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_picture_over_5_MB_or_an_html_file_is_refused()
    {
        var (_, admin) = await app.CompanyAsync("Falsche Bilder");
        var client = app.ClientAs(admin);
        var item = await ItemsFactory.PostAsync(client, new { name = "Lautsprecher" });

        async Task<HttpResponseMessage> UploadAsync(byte[] bytes, string name, string type)
        {
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(type);
            form.Add(file, "file", name);
            return await client.PostAsync(new Uri($"/api/apps/v1/items/{item.Id}/images", UriKind.Relative), form);
        }

        using (var html = await UploadAsync("<!doctype html><html><script>alert(1)</script></html>"u8.ToArray(), "bild.png", "image/png"))
        {
            Assert.Equal("file", (await html.ProblemAsync(HttpStatusCode.UnprocessableEntity, "type_not_allowed")).GetProperty("field").GetString());
        }

        using (var svg = await UploadAsync("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray(), "evil.svg", "image/svg+xml"))
        {
            await svg.ProblemAsync(HttpStatusCode.UnprocessableEntity, "type_not_allowed");
        }

        var large = new byte[(5 * 1024 * 1024) + 10];
        Png.CopyTo(large, 0);
        using (var tooLarge = await UploadAsync(large, "gross.png", "image/png"))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        }

        using var fine = await UploadAsync(Png, "front.png", "image/png");
        Assert.Equal(HttpStatusCode.Created, fine.StatusCode);
        var images = await client.GetJsonAsync<List<ItemImageDto>>($"/api/apps/v1/items/{item.Id}/images");
        Assert.True(Assert.Single(images).IsMain);
        using var content = await client.GetAsync(new Uri($"/api/apps/v1/items/{item.Id}/images/{images[0].Id}/content", UriKind.Relative));
        Assert.Equal(Png, await content.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", content.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [DatabaseFact]
    public async Task Every_page_is_drawn_and_the_form_creates_an_item()
    {
        var (_, admin) = await app.CompanyAsync("Seiten");
        var client = app.ClientAs(admin);
        var category = await client.PostJsonAsync<object, CategoryDto>("/api/apps/v1/items/categories", new { name = "Kabel" });
        var cable = await ItemsFactory.PostAsync(client, new { name = "Lautsprecherkabel", salesPrice = 68m, purchasePrice = 31m, categoryId = category.Id, description = "## Daten\n- **2×2,5 mm²**" });
        await client.PostJsonAsync<object, ItemPriceDto>($"/api/apps/v1/items/{cable.Id}/prices", new { minQuantity = 5m, price = 62m });
        await app.AsAsync(admin, sp => sp.GetRequiredService<ItemImageService>().AddAsync(cable.Id, Upload("kabel.png"), "Rolle"));

        var list = await client.AssertPageAsync("/items", "Artikel");
        Assert.Contains("Lautsprecherkabel", list, StringComparison.Ordinal);

        // a row has one title on a phone: the name, not the number as well
        Assert.Matches("data-column=\"name\" class=\"mat-table__primary\"", list);
        Assert.DoesNotMatch("data-column=\"number\" class=\"[^\"]*mat-table__primary", list);
        var overview = await client.AssertPageAsync("/items/Details?id=" + cable.Id);
        Assert.Contains("<h3>Daten</h3>", overview, StringComparison.Ordinal);
        Assert.Contains("54,4 %", overview, StringComparison.Ordinal);
        Assert.Contains("62,00", await client.AssertPageAsync($"/items/Details?id={cable.Id}&tab=prices"), StringComparison.Ordinal);
        Assert.Contains("/items/Image?id=", await client.AssertPageAsync($"/items/Details?id={cable.Id}&tab=images"), StringComparison.Ordinal);
        await client.AssertPageAsync($"/items/Details?id={cable.Id}&tab=variants");
        var edit = await client.AssertPageAsync("/items/Edit?id=" + cable.Id);
        Assert.Matches("<input[^>]*name=\"SalesPrice\"[^>]*value=\"68\\.00\"", edit);
        Assert.Contains("Der Preis gilt netto,", await client.AssertPageAsync("/items/Price?id=" + cable.Id), StringComparison.Ordinal);
        Assert.Contains("Kabel", await client.AssertPageAsync("/items/Categories"), StringComparison.Ordinal);
        await client.AssertPageAsync("/items/Categories/Edit?id=" + category.Id);

        // the form of a new item: a number from the range, the price typed the German way
        var form = await client.AssertPageAsync("/items/Edit");
        Assert.Contains("A-00002", form, StringComparison.Ordinal);
        using var created = await client.PostFormAsync("/items/Edit", new Dictionary<string, string>
        {
            ["Kind"] = "Goods",
            ["Name"] = "Aktiv-Subwoofer SW-10",
            ["SalesPrice"] = "420,00",
            ["PriceMode"] = "Net",
            ["RateClass"] = "standard",
            ["Unit"] = "stueck",
            ["Status"] = "Active",
            ["TracksStock"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var found = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().GetByNumberAsync("A-00002"));
        Assert.Equal((420m, "Aktiv-Subwoofer SW-10"), (found!.SalesPrice, found.Name));

        // a wrong form comes back with the error at its field
        using var wrong = await client.PostFormAsync("/items/Edit", new Dictionary<string, string> { ["Kind"] = "Goods", ["Name"] = "X", ["Gtin"] = "123" });
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("GTIN", System.Net.WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        // a person who may only read sees no purchase price and no button to edit
        var viewer = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, MatBiz.Items.ItemsModule.Read));
        var seen = await viewer.AssertPageAsync("/items/Details?id=" + cable.Id);
        Assert.DoesNotContain("54,4 %", seen, StringComparison.Ordinal);
        Assert.DoesNotContain("/items/Edit?id=", seen, StringComparison.Ordinal);
        using var forbidden = await viewer.GetAsync(new Uri("/items/Edit", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    private static FileUpload Upload(string name) => new(name, Png.Length, new MemoryStream(Png));
}
