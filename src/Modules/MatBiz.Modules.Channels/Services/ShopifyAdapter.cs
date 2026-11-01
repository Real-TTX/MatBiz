using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Modules.Channels.Data;
using MatBiz.Sdk.Contracts;

namespace MatBiz.Modules.Channels.Services;

/// <summary>
/// Shopify through the Admin GraphQL API (the REST product API is deprecated): an offer is a product with one variant, written with <c>productSet</c>
/// (create or update in one call, pictures as staged uploads only when they changed); ending sets the product to DRAFT; orders are read with
/// <c>orders(query: "created_at:&gt;=…")</c>. Token and shop come from the settings of the tenant.
/// </summary>
public sealed class ShopifyAdapter(IHttpClientFactory http, ISettings settings, IEnumerable<IProductImages> images) : IChannelAdapter
{
    public const string ClientName = "channels.shopify";

    /// <summary>The version of the Admin API (Shopify keeps a version for a year; update with the next one).</summary>
    public const string ApiVersion = "2026-07";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ChannelKind Channel => ChannelKind.Shopify;

    private string? Domain => settings.Get(ChannelsModule.ModuleId, ChannelsModule.Settings.ShopifyDomain);

    private string? Token => settings.Get(ChannelsModule.ModuleId, ChannelsModule.Settings.ShopifyToken);

    public bool IsConfigured => Missing is null;

    public string? Missing => string.IsNullOrWhiteSpace(Domain) ? "Shopify: die Shop-Adresse fehlt in den Einstellungen."
        : string.IsNullOrWhiteSpace(Token) ? "Shopify: das Zugriffstoken fehlt in den Einstellungen." : null;

    public async Task<PublishResult> PublishAsync(Listing listing, AdText ad, CancellationToken ct)
    {
        if (ad.Price is not { } price)
        {
            return PublishResult.Failed("Der Artikel hat keinen Preis.");
        }

        var location = settings.Get(ChannelsModule.ModuleId, ChannelsModule.Settings.ShopifyLocation) is { Length: > 0 } configured ? configured : await FirstLocationAsync(ct);
        var variant = new JsonObject
        {
            ["optionValues"] = new JsonArray(new JsonObject { ["optionName"] = "Title", ["name"] = "Default Title" }),
            ["price"] = price.ToString("0.00", CultureInfo.InvariantCulture),
            ["sku"] = ad.Number,
            ["inventoryItem"] = new JsonObject { ["tracked"] = true },
        };
        if (ad.Gtin is not null)
        {
            variant["barcode"] = ad.Gtin;
        }

        if (ad.CompareAtPrice is { } compare)
        {
            variant["compareAtPrice"] = compare.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (location is not null)
        {
            variant["inventoryQuantities"] = new JsonArray(new JsonObject { ["locationId"] = location, ["name"] = "available", ["quantity"] = ad.Quantity });
        }

        JsonArray variants = [variant];
        JsonArray productOptions = [new JsonObject { ["name"] = "Title", ["values"] = new JsonArray(new JsonObject { ["name"] = "Default Title" }) }];
        if (ad.Variants.Count > 0)
        {
            productOptions = [.. ad.Options.Select(o => (JsonNode)new JsonObject
            {
                ["name"] = o.Name, ["values"] = new JsonArray([.. o.Values.Select(v => (JsonNode)new JsonObject { ["name"] = v })]),
            })];
            variants = [.. ad.Variants.Where(v => v.Price is not null).Select(v =>
            {
                var node = new JsonObject
                {
                    ["optionValues"] = new JsonArray([.. ad.Options.Select(o => (JsonNode)new JsonObject { ["optionName"] = o.Name, ["name"] = v.Values.GetValueOrDefault(o.Name) ?? o.Values[0] })]),
                    ["price"] = v.Price!.Value.ToString("0.00", CultureInfo.InvariantCulture),
                    ["sku"] = v.Number,
                    ["inventoryItem"] = new JsonObject { ["tracked"] = true },
                };
                if (v.Gtin is not null) { node["barcode"] = v.Gtin; }
                if (v.CompareAtPrice is { } c) { node["compareAtPrice"] = c.ToString("0.00", CultureInfo.InvariantCulture); }
                if (location is not null)
                {
                    node["inventoryQuantities"] = new JsonArray(new JsonObject { ["locationId"] = location, ["name"] = "available", ["quantity"] = v.Quantity });
                }

                return (JsonNode)node;
            })];
        }

        var input = new JsonObject
        {
            ["title"] = ad.Title,
            ["descriptionHtml"] = ad.Html,
            ["status"] = "ACTIVE",
            ["handle"] = ad.Handle,
            ["seo"] = new JsonObject { ["title"] = ad.SeoTitle ?? ad.Title, ["description"] = ad.SeoDescription ?? "" },
            ["productOptions"] = productOptions,
            ["variants"] = variants,
        };
        if (ad.Manufacturer is not null)
        {
            input["vendor"] = ad.Manufacturer;
        }

        // Pictures only when they changed: the list of files of productSet replaces the pictures of the product.
        var imageKey = string.Join(',', ad.Images);
        if (imageKey != (listing.SyncedImages ?? "") && images.FirstOrDefault() is { } source)
        {
            var files = new JsonArray();
            foreach (var id in ad.Images.Take(20))
            {
                if (await UploadAsync(source, id, ct) is { } uploaded)
                {
                    files.Add(new JsonObject { ["originalSource"] = uploaded, ["contentType"] = "IMAGE", ["alt"] = ad.Title });
                }
            }

            input["files"] = files;
        }

        var variables = new JsonObject { ["input"] = input };
        if (listing.ExternalId is { Length: > 0 } existing)
        {
            variables["identifier"] = new JsonObject { ["id"] = existing };
        }

        var data = await QueryAsync("""
            mutation Set($input: ProductSetInput!, $identifier: ProductSetIdentifiers) {
              productSet(input: $input, identifier: $identifier, synchronous: true) {
                product { id onlineStoreUrl }
                userErrors { field message }
              }
            }
            """, variables, ct);
        if (Errors(data?["productSet"]) is { } error)
        {
            return PublishResult.Failed(error);
        }

        var product = data?["productSet"]?["product"];
        var gid = product?["id"]?.GetValue<string>();
        if (gid is null)
        {
            return PublishResult.Failed("Shopify hat kein Produkt zurückgegeben.");
        }

        var url = product?["onlineStoreUrl"]?.GetValue<string>() ?? $"https://admin.shopify.com/store/{Domain!.Split('.')[0]}/products/{gid.Split('/')[^1]}";
        return new PublishResult(gid, url, null) { SyncedImages = imageKey };
    }

    public async Task<string?> EndAsync(Listing listing, CancellationToken ct)
    {
        var data = await QueryAsync("""
            mutation End($product: ProductUpdateInput!) {
              productUpdate(product: $product) { product { id status } userErrors { field message } }
            }
            """, new JsonObject { ["product"] = new JsonObject { ["id"] = listing.ExternalId, ["status"] = "DRAFT" } }, ct);
        return Errors(data?["productUpdate"]);
    }

    public async Task<IReadOnlyList<ExternalOrder>> FetchOrdersAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var result = new List<ExternalOrder>();
        string? cursor = null;
        for (var page = 0; page < 10; page++)
        {
            var data = await QueryAsync("""
                query Orders($query: String!, $after: String) {
                  orders(first: 50, after: $after, query: $query, sortKey: CREATED_AT) {
                    pageInfo { hasNextPage endCursor }
                    nodes {
                      id name createdAt email cancelledAt
                      currentTotalPriceSet { shopMoney { amount currencyCode } }
                      totalShippingPriceSet { shopMoney { amount } }
                      shippingAddress { name address1 address2 zip city countryCodeV2 }
                      billingAddress { name address1 address2 zip city countryCodeV2 }
                      customer { displayName }
                      lineItems(first: 50) { nodes { title quantity sku product { id } originalUnitPriceSet { shopMoney { amount } } } }
                    }
                  }
                }
                """, new JsonObject { ["query"] = $"created_at:>='{sinceUtc:yyyy-MM-ddTHH:mm:ssZ}'", ["after"] = cursor }, ct);
            var orders = data?["orders"];
            foreach (var o in orders?["nodes"]?.AsArray() ?? [])
            {
                if (o is null || o["cancelledAt"] is JsonValue)
                {
                    continue;
                }

                var address = o["shippingAddress"] as JsonObject ?? o["billingAddress"] as JsonObject;
                var items = (o["lineItems"]?["nodes"]?.AsArray() ?? []).Where(i => i is not null).Select(i => new ExternalOrderItem(
                    i!["product"]?["id"]?.GetValue<string>(), i["sku"]?.GetValue<string>(), i["title"]?.GetValue<string>() ?? "Artikel",
                    i["quantity"]?.GetValue<decimal>() ?? 1m, Money(i["originalUnitPriceSet"]))).ToList();
                result.Add(new ExternalOrder(
                    o["name"]?.GetValue<string>() ?? o["id"]!.GetValue<string>(),
                    DateTime.Parse(o["createdAt"]!.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                    address?["name"]?.GetValue<string>() ?? o["customer"]?["displayName"]?.GetValue<string>() ?? "Shopify-Kunde",
                    o["email"]?.GetValue<string>(),
                    string.Join(' ', new[] { address?["address1"]?.GetValue<string>(), address?["address2"]?.GetValue<string>() }.Where(x => !string.IsNullOrWhiteSpace(x))),
                    address?["zip"]?.GetValue<string>(), address?["city"]?.GetValue<string>(), address?["countryCodeV2"]?.GetValue<string>(),
                    Money(o["currentTotalPriceSet"]), Money(o["totalShippingPriceSet"]),
                    o["currentTotalPriceSet"]?["shopMoney"]?["currencyCode"]?.GetValue<string>() ?? "EUR", items));
            }

            if (orders?["pageInfo"]?["hasNextPage"]?.GetValue<bool>() != true)
            {
                break;
            }

            cursor = orders["pageInfo"]?["endCursor"]?.GetValue<string>();
        }

        return result;
    }

    /// <summary>The products of the shop (for the first import into MatBiz): id, title, vendor, html, price, sku, barcode, picture addresses.</summary>
    public async Task<IReadOnlyList<ShopifyProduct>> ProductsAsync(CancellationToken ct)
    {
        var result = new List<ShopifyProduct>();
        string? cursor = null;
        for (var page = 0; page < 40; page++)
        {
            var data = await QueryAsync("""
                query Products($after: String) {
                  products(first: 50, after: $after) {
                    pageInfo { hasNextPage endCursor }
                    nodes {
                      id title vendor status descriptionHtml onlineStoreUrl
                      variants(first: 1) { nodes { price sku barcode } }
                      media(first: 10) { nodes { ... on MediaImage { image { url } } } }
                    }
                  }
                }
                """, new JsonObject { ["after"] = cursor }, ct);
            var products = data?["products"];
            foreach (var p in products?["nodes"]?.AsArray() ?? [])
            {
                var variant = p?["variants"]?["nodes"]?.AsArray().FirstOrDefault();
                result.Add(new ShopifyProduct(p!["id"]!.GetValue<string>(), p["title"]?.GetValue<string>() ?? "", p["vendor"]?.GetValue<string>(),
                    p["status"]?.GetValue<string>() ?? "", p["descriptionHtml"]?.GetValue<string>(),
                    decimal.TryParse(variant?["price"]?.GetValue<string>(), NumberStyles.Number, CultureInfo.InvariantCulture, out var price) ? price : null,
                    variant?["sku"]?.GetValue<string>(), variant?["barcode"]?.GetValue<string>(), p["onlineStoreUrl"]?.GetValue<string>(),
                    [.. (p["media"]?["nodes"]?.AsArray() ?? []).Select(m => m?["image"]?["url"]?.GetValue<string>()).OfType<string>()]));
            }

            if (products?["pageInfo"]?["hasNextPage"]?.GetValue<bool>() != true)
            {
                break;
            }

            cursor = products["pageInfo"]?["endCursor"]?.GetValue<string>();
        }

        return result;
    }

    private async Task<string?> FirstLocationAsync(CancellationToken ct)
    {
        var data = await QueryAsync("query { locations(first: 1) { nodes { id } } }", new JsonObject(), ct);
        return data?["locations"]?["nodes"]?.AsArray().FirstOrDefault()?["id"]?.GetValue<string>();
    }

    /// <summary>A picture as a staged upload: Shopify gives a target, the bytes go there, the resource address goes into the product.</summary>
    private async Task<string?> UploadAsync(IProductImages source, long imageId, CancellationToken ct)
    {
        var file = await source.OpenAsync(imageId, ct);
        if (file is null)
        {
            return null;
        }

        await using var content = file.Content;
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        var data = await QueryAsync("""
            mutation Stage($input: [StagedUploadInput!]!) {
              stagedUploadsCreate(input: $input) {
                stagedTargets { url resourceUrl parameters { name value } }
                userErrors { field message }
              }
            }
            """, new JsonObject
        {
            ["input"] = new JsonArray(new JsonObject
            {
                ["resource"] = "IMAGE", ["filename"] = file.FileName, ["mimeType"] = file.ContentType, ["httpMethod"] = "POST",
                ["fileSize"] = buffer.Length.ToString(CultureInfo.InvariantCulture),
            }),
        }, ct);
        var target = data?["stagedUploadsCreate"]?["stagedTargets"]?.AsArray().FirstOrDefault();
        if (target?["url"]?.GetValue<string>() is not { } url)
        {
            return null;
        }

        using var form = new MultipartFormDataContent();
        foreach (var parameter in target["parameters"]?.AsArray() ?? [])
        {
            form.Add(new StringContent(parameter!["value"]!.GetValue<string>()), parameter["name"]!.GetValue<string>());
        }

        var bytes = new ByteArrayContent(buffer.ToArray());
        bytes.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType);
        form.Add(bytes, "file", file.FileName);
        using var client = http.CreateClient(ClientName);
        using var response = await client.PostAsync(url, form, ct);
        return response.IsSuccessStatusCode ? target["resourceUrl"]?.GetValue<string>() : null;
    }

    private async Task<JsonNode?> QueryAsync(string query, JsonObject variables, CancellationToken ct)
    {
        using var client = http.CreateClient(ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{Domain}/admin/api/{ApiVersion}/graphql.json")
        {
            Content = JsonContent.Create(new JsonObject { ["query"] = query, ["variables"] = variables }, options: Json),
        };
        request.Headers.Add("X-Shopify-Access-Token", Token);
        using var response = await client.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Shopify antwortet {(int)response.StatusCode}: {Trim(body)}");
        }

        var node = JsonNode.Parse(body);
        if (node?["errors"] is JsonArray errors && errors.Count > 0)
        {
            throw new InvalidOperationException("Shopify: " + string.Join("; ", errors.Select(e => e?["message"]?.GetValue<string>())));
        }

        return node?["data"];
    }

    private static string? Errors(JsonNode? payload)
        => payload?["userErrors"]?.AsArray() is { Count: > 0 } errors
            ? "Shopify: " + string.Join("; ", errors.Select(e => e?["message"]?.GetValue<string>()))
            : null;

    private static decimal Money(JsonNode? set)
        => decimal.TryParse(set?["shopMoney"]?["amount"]?.GetValue<string>(), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : 0m;

    private static string Trim(string body) => body.Length > 300 ? body[..300] : body;
}

/// <summary>A product of a Shopify shop, for the first import.</summary>
public sealed record ShopifyProduct(string Id, string Title, string? Vendor, string Status, string? DescriptionHtml, decimal? Price, string? Sku, string? Barcode,
    string? Url, IReadOnlyList<string> ImageUrls);
