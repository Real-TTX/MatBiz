using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Channels;
using MatBiz.Modules.Channels.Services;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Products;
using MatBiz.Modules.Sales;
using MatBiz.Web.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>
/// The sales channels (Phase 4c, H2): a single piece on two channels without API (as the browser extension reports it), a sale on one ends the other
/// and becomes a confirmed order in sales; an article that is no longer for sale ends its offers.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class ChannelsTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<(long Tenant, HttpClient Client, long Product)> SetUpAsync(string name)
    {
        var tenant = await app.CreateTenantAsync(name);
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write, ProductsModule.Permissions.Write, ChannelsModule.Permissions.Read,
            ChannelsModule.Permissions.Write, SalesModule.Permissions.Read));
        var customer = await (await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Online-Kunden" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var settings = sp.GetRequiredService<SettingsService>();
            Assert.Empty(await settings.SaveAsync(ChannelsModule.ModuleId, tenant, new Dictionary<string, string?>
            {
                ["kleinanzeigen.enabled"] = "true", ["kleinanzeigen.markup"] = "10", ["audiomarkt.enabled"] = "true",
                ["adFooter"] = "Abholung in Bremen oder versicherter Versand.",
            }, new HashSet<string>()));
            Assert.Empty(await settings.SaveAsync(SalesModule.ModuleId, tenant, new Dictionary<string, string?>
            {
                ["channelCustomer"] = customer.GetProperty("number").GetString(),
            }, new HashSet<string>()));
            return 0;
        });

        var product = await (await client.PostAsJsonAsync("/api/v1/products/products", new
        {
            name = "TD 160 Plattenspieler", manufacturer = "Thorens", salesPrice = 449m, vatRate = 19m, condition = "gebraucht", isUnique = true, marginScheme = true,
            conditionNote = "Haube mit leichten Kratzern.", description = "Ein Klassiker mit **Subchassis**.",
        })).Content.ReadFromJsonAsync<JsonElement>(Json);
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);
        return (tenant, client, product.GetProperty("id").GetInt64());
    }

    [DatabaseFact]
    public async Task A_sale_on_one_channel_ends_the_single_piece_elsewhere_and_becomes_an_order()
    {
        var (_, client, productId) = await SetUpAsync("Kanäle A");
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();

        // eBay is not switched on.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/channels/listings", new { productId, channel = "Ebay" })).StatusCode);

        var ka = await ReadAsync(await client.PostAsJsonAsync("/api/v1/channels/listings", new { productId, channel = "Kleinanzeigen" }), HttpStatusCode.Created);
        Assert.Equal("Queued", ka.GetProperty("status").GetString());
        Assert.Equal(493.90m, ka.GetProperty("price").GetDecimal());
        Assert.Equal("Thorens TD 160 Plattenspieler", ka.GetProperty("title").GetString());
        var am = await ReadAsync(await client.PostAsJsonAsync("/api/v1/channels/listings", new { productId, channel = "AudioMarkt", price = 470m }), HttpStatusCode.Created);
        var kaId = ka.GetProperty("id").GetInt64();
        var amId = am.GetProperty("id").GetInt64();

        // What the browser extension sees: a task and the text of the ad.
        var tasks = await client.GetFromJsonAsync<JsonElement>("/api/v1/channels/tasks?channel=Kleinanzeigen", Json);
        Assert.Equal("publish", tasks[0].GetProperty("action").GetString());
        var ad = await client.GetFromJsonAsync<JsonElement>($"/api/v1/channels/listings/{kaId}/ad", Json);
        var text = ad.GetProperty("ad").GetProperty("text").GetString()!;
        Assert.Contains("Zustand: Gebraucht", text, StringComparison.Ordinal);
        Assert.Contains("Haube mit leichten Kratzern.", text, StringComparison.Ordinal);
        Assert.Contains("Differenzbesteuert", text, StringComparison.Ordinal);
        Assert.Contains("Abholung in Bremen", text, StringComparison.Ordinal);
        Assert.Contains("<strong>Subchassis</strong>", ad.GetProperty("ad").GetProperty("html").GetString(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/v1/channels/listings/{kaId}/published", new { externalId = "1", url = "javascript:alert(1)" })).StatusCode);
        var online = await ReadAsync(await client.PostAsJsonAsync($"/api/v1/channels/listings/{kaId}/published",
            new { externalId = "2981234567", url = "https://www.kleinanzeigen.de/s-anzeige/thorens-td-160/2981234567" }), HttpStatusCode.OK);
        Assert.Equal("Active", online.GetProperty("status").GetString());
        await ReadAsync(await client.PostAsJsonAsync($"/api/v1/channels/listings/{amId}/published", new { url = "https://www.audio-markt.de/anzeige/123" }), HttpStatusCode.OK);

        // Sold through Kleinanzeigen: the offer on Audio-Markt has to be deleted there.
        var sold = await ReadAsync(await client.PostAsJsonAsync($"/api/v1/channels/listings/{kaId}/sold", new { price = 480m, buyerName = "Max Muster" }), HttpStatusCode.OK);
        Assert.Equal("Sold", sold.GetProperty("status").GetString());
        var other = await client.GetFromJsonAsync<JsonElement>($"/api/v1/channels/listings/{amId}", Json);
        Assert.Equal("Ending", other.GetProperty("status").GetString());
        Assert.Equal("verkauft über Kleinanzeigen", other.GetProperty("endReason").GetString());
        var endTask = await client.GetFromJsonAsync<JsonElement>("/api/v1/channels/tasks?channel=AudioMarkt", Json);
        Assert.Equal("end", endTask[0].GetProperty("action").GetString());
        Assert.Equal("Ended", (await ReadAsync(await client.PostAsJsonAsync($"/api/v1/channels/listings/{amId}/ended", new { }), HttpStatusCode.OK))
            .GetProperty("status").GetString());

        // The sale becomes a confirmed order of the channel customer, under the margin scheme, the buyer as delivery address.
        await dispatcher.DispatchOnceAsync(CancellationToken.None);
        await dispatcher.DispatchOnceAsync(CancellationToken.None);
        var orders = await client.GetFromJsonAsync<JsonElement>("/api/v1/sales/documents?kind=Order", Json);
        Assert.Equal(1, orders.GetProperty("total").GetInt32());
        var orderId = orders.GetProperty("items")[0].GetProperty("id").GetInt64();
        var order = await client.GetFromJsonAsync<JsonElement>($"/api/v1/sales/documents/{orderId}", Json);
        Assert.Equal("Confirmed", order.GetProperty("status").GetString());
        Assert.StartsWith("Kleinanzeigen MB-", order.GetProperty("customerReference").GetString(), StringComparison.Ordinal);
        Assert.Equal(480m, order.GetProperty("grossTotal").GetDecimal());
        Assert.True(order.GetProperty("lines")[0].GetProperty("marginScheme").GetBoolean());

        var channelOrders = await client.GetFromJsonAsync<JsonElement>("/api/v1/channels/orders", Json);
        Assert.Equal("Max Muster", channelOrders.GetProperty("items")[0].GetProperty("buyerName").GetString());

        // A single piece that is sold cannot be offered again on the same channel.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/channels/listings", new { productId, channel = "Kleinanzeigen" })).StatusCode);
    }

    [DatabaseFact]
    public async Task An_article_that_is_no_longer_for_sale_ends_its_offers()
    {
        var (_, client, productId) = await SetUpAsync("Kanäle B");
        var ka = await ReadAsync(await client.PostAsJsonAsync("/api/v1/channels/listings", new { productId, channel = "Kleinanzeigen" }), HttpStatusCode.Created);
        var am = await ReadAsync(await client.PostAsJsonAsync("/api/v1/channels/listings", new { productId, channel = "AudioMarkt" }), HttpStatusCode.Created);
        await client.PostAsJsonAsync($"/api/v1/channels/listings/{ka.GetProperty("id").GetInt64()}/published", new { url = "https://www.kleinanzeigen.de/s-anzeige/1" });

        // A change of the article: the offer online needs an update.
        await client.PutAsJsonAsync($"/api/v1/products/products/{productId}", new { name = "TD 160 Plattenspieler", manufacturer = "Thorens", salesPrice = 429m, vatRate = 19m,
            condition = "gebraucht", isUnique = true, marginScheme = true });
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);
        var changed = await client.GetFromJsonAsync<JsonElement>($"/api/v1/channels/listings/{ka.GetProperty("id").GetInt64()}", Json);
        Assert.True(changed.GetProperty("needsUpdate").GetBoolean());
        Assert.Equal(471.90m, changed.GetProperty("price").GetDecimal());

        await client.PutAsJsonAsync($"/api/v1/products/products/{productId}", new { name = "TD 160 Plattenspieler", status = "Inactive", salesPrice = 429m, vatRate = 19m });
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);
        Assert.Equal("Ending", (await client.GetFromJsonAsync<JsonElement>($"/api/v1/channels/listings/{ka.GetProperty("id").GetInt64()}", Json)).GetProperty("status").GetString());
        Assert.Equal("Ended", (await client.GetFromJsonAsync<JsonElement>($"/api/v1/channels/listings/{am.GetProperty("id").GetInt64()}", Json)).GetProperty("status").GetString());
    }

    [DatabaseFact]
    public async Task Another_module_creates_articles_through_the_catalog_with_the_rules_of_products()
    {
        var tenant = await app.CreateTenantAsync("Kanäle C");
        var (id, number) = await app.AsAdminInAsync(tenant, async sp =>
        {
            var catalog = sp.GetRequiredService<MatBiz.Sdk.Contracts.IProductCatalog>();
            var refused = await catalog.CreateAsync(new MatBiz.Sdk.Contracts.ProductDraft("  ", null, 10m, null, null, null));
            Assert.Null(refused.Id);
            Assert.True(refused.Errors.ContainsKey("Name"));
            var made = await catalog.CreateAsync(new MatBiz.Sdk.Contracts.ProductDraft("Revox B77", "## Bandmaschine\n\nZweispur.", 1190m, "123", "Revox", null));
            return (made.Id!.Value, made.Number);
        });

        var client = app.ApiClient(await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Read));
        var product = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/products/{id}", Json);
        Assert.Equal(number, product.GetProperty("number").GetString());
        Assert.Equal(1000m, product.GetProperty("salesPrice").GetDecimal());
        Assert.Equal("Revox", product.GetProperty("manufacturer").GetString());

        // An invalid EAN from the shop is left out instead of refusing the article.
        Assert.Equal(JsonValueKind.Null, product.GetProperty("gtin").ValueKind);

        // The file for the MatCMS shop: the article number as the address, the final price in German notation.
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);
        var file = await app.AsAdminInAsync(tenant, sp => sp.GetRequiredService<MatCmsExport>().BuildAsync(CancellationToken.None));
        var text = System.Text.Encoding.UTF8.GetString(file.Content).TrimStart('﻿');
        Assert.StartsWith("slug;title;summary;description;price;compare;tax;sku;stock;active;category;seo_title;seo_description\r\n", text, StringComparison.Ordinal);
        Assert.Contains($"revox-b77;Revox B77;;<h3>Bandmaschine</h3><p>Zweispur.</p>;1190,00;;19;{number};;ja;", text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_page_of_an_article_chooses_its_channels_and_publishes_them()
    {
        var (tenant, client, productId) = await SetUpAsync("Kanäle D");
        var (states, problems) = await app.AsAdminInAsync(tenant, async sp =>
        {
            var choice = sp.GetRequiredService<MatBiz.Sdk.Contracts.IProductChannels>();
            var problems = await choice.SaveAsync(productId,
            [
                new("Kleinanzeigen", true, null, "Elektronik > Audio & Hifi"), new("AudioMarkt", true, 470m), new("Ebay", true),
            ], publish: true);
            return (await choice.OfAsync(productId), problems);
        });

        // eBay is off: refused; the two others wait for the browser extension.
        Assert.True(problems.ContainsKey("Ebay"));
        Assert.Equal(["Kleinanzeigen", "AudioMarkt"], states.Where(s => s.Selected).Select(s => s.Key));
        var listings = await client.GetFromJsonAsync<JsonElement>($"/api/v1/channels/listings?productId={productId}", Json);
        Assert.All(listings.GetProperty("items").EnumerateArray(), l => Assert.Equal("Queued", l.GetProperty("status").GetString()));
        Assert.Equal(470m, listings.GetProperty("items").EnumerateArray().Single(l => l.GetProperty("channel").GetString() == "AudioMarkt").GetProperty("price").GetDecimal());

        // Saving without publishing keeps the state; unchecking ends.
        await app.AsAdminInAsync(tenant, async sp => await sp.GetRequiredService<MatBiz.Sdk.Contracts.IProductChannels>()
            .SaveAsync(productId, [new("Kleinanzeigen", true), new("AudioMarkt", false)], publish: false));
        listings = await client.GetFromJsonAsync<JsonElement>($"/api/v1/channels/listings?productId={productId}", Json);
        Assert.Equal("Ended", listings.GetProperty("items").EnumerateArray().Single(l => l.GetProperty("channel").GetString() == "AudioMarkt").GetProperty("status").GetString());
        Assert.Equal("Queued", listings.GetProperty("items").EnumerateArray().Single(l => l.GetProperty("channel").GetString() == "Kleinanzeigen").GetProperty("status").GetString());
    }

    [DatabaseFact]
    public async Task Articles_get_a_unique_shop_address_and_a_struck_through_price()
    {
        var tenant = await app.CreateTenantAsync("Kanäle E");
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Write, ProductsModule.Permissions.Read));
        var first = await ReadAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Thorens TD 160", salesPrice = 400m, compareAtPrice = 500m }), HttpStatusCode.Created);
        var second = await ReadAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Thorens TD 160" }), HttpStatusCode.Created);
        Assert.Equal("thorens-td-160", first.GetProperty("handle").GetString());
        Assert.Equal("thorens-td-160-2", second.GetProperty("handle").GetString());
        Assert.Equal(500m, first.GetProperty("compareAtPrice").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Billig", salesPrice = 400m, compareAtPrice = 300m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "X", handle = "Mit Leerzeichen" })).StatusCode);
        Assert.Equal("schallplatten-spieler-aeoeue", MatBiz.Modules.Products.Services.ProductService.Slug("Schallplatten-Spieler äöü!"));
    }

    [Fact]
    public void Article_texts_become_safe_html()
    {
        Assert.Equal("<h3>Klang</h3><ul><li><strong>warm</strong></li><li>ruhig</li></ul><p>&lt;script&gt; bleibt Text</p>",
            ChannelService.Html("## Klang\n- **warm**\n- ruhig\n\n<script> bleibt Text"));
        Assert.Equal("Klang\n- warm", ChannelService.Plain("## Klang\n- **warm**"));
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }
}
