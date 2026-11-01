using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MatBiz.Modules.Channels;
using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;

namespace MatBiz.Tests.Platform;

/// <summary>
/// The Shopify and eBay adapters against a recorded conversation (no real shop): what they send (GraphQL mutations, Sell API calls, headers) and how
/// they read the answers (ids, addresses, orders).
/// </summary>
public sealed class ChannelAdapterTests
{
    private sealed class Settings(Dictionary<string, string> values) : ISettings
    {
        public string? Get(string moduleId, string key) => moduleId == ChannelsModule.ModuleId && values.TryGetValue(key, out var v) ? v : null;
    }

    /// <summary>Answers each request with the next handler that accepts it, and records the requests.</summary>
    private sealed class FakeHttp(Func<HttpRequestMessage, string, (HttpStatusCode, string, Uri?)> answer) : HttpMessageHandler, IHttpClientFactory
    {
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));
            var (status, json, location) = answer(request, body);
            var response = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (location is not null)
            {
                response.Headers.Location = location;
            }

            return response;
        }
    }

    private sealed class Platform : IPlatformContext
    {
        public long? UserId => null;
        public string? UserName => "Test";
        public long? TenantId => 7;
        public string? TenantName => "Test";
        public bool IsAuthenticated => true;
        public bool IsAdmin => true;
        public bool Has(string permission) => true;
        public string CorrelationId => "test";
        public string? IpAddress => null;
        public IDisposable RunAs(long? userId, long? tenantId, string name, bool isAdmin = true) => throw new NotSupportedException();
    }

    private static AdText Ad(decimal price = 449m) => new(1, "A-00001", "Thorens TD 160", "Text", "<p>Text</p>", price, "EUR", "gebraucht", "Gebraucht",
        "Haube verkratzt", "Thorens", "TD 160", null, "4711", true, true, []);

    [Fact]
    public async Task Shopify_creates_a_product_with_productSet_and_reads_its_id()
    {
        var http = new FakeHttp((request, body) => body.Contains("locations(first: 1)", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, """{"data":{"locations":{"nodes":[{"id":"gid://shopify/Location/1"}]}}}""", null)
            : (HttpStatusCode.OK, """{"data":{"productSet":{"product":{"id":"gid://shopify/Product/99","onlineStoreUrl":"https://topas.example/products/td-160"},"userErrors":[]}}}""", null));
        var adapter = new ShopifyAdapter(http, new Settings(new() { [ChannelsModule.Settings.ShopifyDomain] = "topas.myshopify.com", [ChannelsModule.Settings.ShopifyToken] = "shpat_x" }), []);

        var result = await adapter.PublishAsync(new Listing { Channel = ChannelKind.Shopify }, Ad(), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal("gid://shopify/Product/99", result.ExternalId);
        Assert.Equal("https://topas.example/products/td-160", result.Url);
        var (request, sent) = http.Requests.Last();
        Assert.Equal($"https://topas.myshopify.com/admin/api/{ShopifyAdapter.ApiVersion}/graphql.json", request.RequestUri!.ToString());
        Assert.Equal("shpat_x", request.Headers.GetValues("X-Shopify-Access-Token").Single());
        var variables = JsonNode.Parse(sent)!["variables"]!;
        Assert.Equal("449.00", variables["input"]!["variants"]![0]!["price"]!.GetValue<string>());
        Assert.Equal("A-00001", variables["input"]!["variants"]![0]!["sku"]!.GetValue<string>());
        Assert.Equal(1, variables["input"]!["variants"]![0]!["inventoryQuantities"]![0]!["quantity"]!.GetValue<int>());
        Assert.Null(variables["identifier"]);
    }

    [Fact]
    public async Task Shopify_gets_an_article_with_variants_as_one_product_with_options()
    {
        var http = new FakeHttp((request, body) => body.Contains("locations(first: 1)", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, """{"data":{"locations":{"nodes":[{"id":"gid://shopify/Location/1"}]}}}""", null)
            : (HttpStatusCode.OK, """{"data":{"productSet":{"product":{"id":"gid://shopify/Product/7","onlineStoreUrl":null},"userErrors":[]}}}""", null));
        var adapter = new ShopifyAdapter(http, new Settings(new() { [ChannelsModule.Settings.ShopifyDomain] = "topas.myshopify.com", [ChannelsModule.Settings.ShopifyToken] = "shpat_x" }), []);
        var ad = Ad() with { };
        ad = ad with
        {
            Options = [new AdOption("Länge", ["1 m", "3 m"])],
            Variants = [new AdVariant(2, "A-00002", new Dictionary<string, string> { ["Länge"] = "1 m" }, 23.80m, null, null, 4),
                new AdVariant(3, "A-00003", new Dictionary<string, string> { ["Länge"] = "3 m" }, 35.70m, 41.65m, "4006381333931", 0)],
        };

        var result = await adapter.PublishAsync(new Listing { Channel = ChannelKind.Shopify }, ad, CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal("https://admin.shopify.com/store/topas/products/7", result.Url);
        var input = JsonNode.Parse(http.Requests.Last().Body)!["variables"]!["input"]!;
        Assert.Equal("Länge", input["productOptions"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(2, input["productOptions"]![0]!["values"]!.AsArray().Count);
        var variants = input["variants"]!.AsArray();
        Assert.Equal(2, variants.Count);
        Assert.Equal("3 m", variants[1]!["optionValues"]![0]!["name"]!.GetValue<string>());
        Assert.Equal("35.70", variants[1]!["price"]!.GetValue<string>());
        Assert.Equal("41.65", variants[1]!["compareAtPrice"]!.GetValue<string>());
        Assert.Equal(4, variants[0]!["inventoryQuantities"]![0]!["quantity"]!.GetValue<int>());
        Assert.Equal("4006381333931", variants[1]!["barcode"]!.GetValue<string>());
    }

    [Fact]
    public async Task Shopify_reports_user_errors_and_reads_orders()
    {
        var http = new FakeHttp((request, body) => body.Contains("orders(", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, """
                {"data":{"orders":{"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[{"id":"gid://shopify/Order/5","name":"#1005","createdAt":"2026-10-30T10:00:00Z",
                 "email":"max@example.test","cancelledAt":null,"currentTotalPriceSet":{"shopMoney":{"amount":"454.90","currencyCode":"EUR"}},
                 "totalShippingPriceSet":{"shopMoney":{"amount":"5.90"}},"shippingAddress":{"name":"Max Muster","address1":"Weg 1","address2":null,"zip":"28195","city":"Bremen","countryCodeV2":"DE"},
                 "customer":{"displayName":"Max"},"lineItems":{"nodes":[{"title":"TD 160","quantity":1,"sku":"A-00001","product":{"id":"gid://shopify/Product/99"},"originalUnitPriceSet":{"shopMoney":{"amount":"449.00"}}}]}}]}}}
                """, null)
            : (HttpStatusCode.OK, """{"data":{"productUpdate":{"product":null,"userErrors":[{"field":["id"],"message":"Product does not exist"}]}}}""", null));
        var adapter = new ShopifyAdapter(http, new Settings(new() { [ChannelsModule.Settings.ShopifyDomain] = "topas.myshopify.com", [ChannelsModule.Settings.ShopifyToken] = "shpat_x" }), []);

        Assert.Equal("Shopify: Product does not exist", await adapter.EndAsync(new Listing { ExternalId = "gid://shopify/Product/1" }, CancellationToken.None));

        var orders = await adapter.FetchOrdersAsync(new DateTime(2026, 10, 29, 0, 0, 0, DateTimeKind.Utc), CancellationToken.None);
        var order = Assert.Single(orders);
        Assert.Equal("#1005", order.ExternalId);
        Assert.Equal("Max Muster", order.BuyerName);
        Assert.Equal(454.90m, order.Total);
        Assert.Equal(5.90m, order.Shipping);
        Assert.Equal("gid://shopify/Product/99", order.Items[0].ListingExternalId);
        Assert.Equal(449m, order.Items[0].Price);
    }

    [Fact]
    public async Task Ebay_puts_the_item_creates_and_publishes_the_offer()
    {
        var http = new FakeHttp((request, body) => request.RequestUri!.AbsolutePath switch
        {
            "/identity/v1/oauth2/token" => (HttpStatusCode.OK, """{"access_token":"v^1.token","expires_in":7200}""", null),
            "/sell/inventory/v1/inventory_item/A-00001" => (HttpStatusCode.NoContent, "", null),
            "/sell/inventory/v1/offer" => (HttpStatusCode.Created, """{"offerId":"5005"}""", null),
            "/sell/inventory/v1/offer/5005/publish" => (HttpStatusCode.OK, """{"listingId":"110012345678"}""", null),
            _ => (HttpStatusCode.NotFound, """{"errors":[{"message":"unexpected"}]}""", null),
        });
        var settings = new Settings(new()
        {
            [ChannelsModule.Settings.EbayClientId] = "app", [ChannelsModule.Settings.EbayClientSecret] = "secret", [ChannelsModule.Settings.EbayRefreshToken] = "refresh",
            [ChannelsModule.Settings.EbayLocation] = "lager", [ChannelsModule.Settings.EbayPaymentPolicy] = "1", [ChannelsModule.Settings.EbayReturnPolicy] = "2",
            [ChannelsModule.Settings.EbayFulfillmentPolicy] = "3", [ChannelsModule.Settings.EbayCategory] = "14969",
        });
        var adapter = new EbayAdapter(http, settings, [], new EbayTokens(), new Platform(), TimeProvider.System);
        Assert.True(adapter.IsConfigured);

        var result = await adapter.PublishAsync(new Listing { Channel = ChannelKind.Ebay }, Ad(), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal("5005", result.ExternalId);
        Assert.Equal("https://www.ebay.de/itm/110012345678", result.Url);
        var item = JsonNode.Parse(http.Requests.Single(r => r.Request.RequestUri!.AbsolutePath.EndsWith("/A-00001", StringComparison.Ordinal)).Body)!;
        Assert.Equal("USED_EXCELLENT", item["condition"]!.GetValue<string>());
        Assert.Equal("Haube verkratzt", item["conditionDescription"]!.GetValue<string>());
        var offer = JsonNode.Parse(http.Requests.Single(r => r.Request.RequestUri!.AbsolutePath == "/sell/inventory/v1/offer").Body)!;
        Assert.Equal("449.00", offer["pricingSummary"]!["price"]!["value"]!.GetValue<string>());
        Assert.Equal("14969", offer["categoryId"]!.GetValue<string>());
        Assert.Equal("EBAY_DE", offer["marketplaceId"]!.GetValue<string>());
        Assert.All(http.Requests.Where(r => r.Request.RequestUri!.AbsolutePath.StartsWith("/sell", StringComparison.Ordinal)),
            r => Assert.Equal("Bearer v^1.token", r.Request.Headers.Authorization!.ToString()));
    }

    [Fact]
    public void Ebay_conditions_and_missing_settings()
    {
        Assert.Equal("NEW", EbayAdapter.Condition(null));
        Assert.Equal("NEW_OTHER", EbayAdapter.Condition("b-ware"));
        Assert.Equal("FOR_PARTS_OR_NOT_WORKING", EbayAdapter.Condition("defekt"));
        var adapter = new EbayAdapter(new FakeHttp((_, _) => (HttpStatusCode.OK, "{}", null)), new Settings([]), [], new EbayTokens(), new Platform(), TimeProvider.System);
        Assert.False(adapter.IsConfigured);
        Assert.Contains("Refresh-Token", adapter.Missing, StringComparison.Ordinal);
    }

    [Fact]
    public void Shopify_html_becomes_article_text()
        => Assert.Equal("## Klang\n\nWarm und **ruhig**.\n\n- Subchassis\n- Haube",
            ShopifyImport.Text("<h2>Klang</h2><p>Warm und <strong>ruhig</strong>.</p><ul><li>Subchassis</li><li>Haube</li></ul>"));
}
