using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using MatBiz.Modules.Channels.Data;
using MatBiz.Sdk.Contracts;

namespace MatBiz.Modules.Channels.Services;

/// <summary>The access tokens of eBay (two hours), per tenant and app, made from the refresh token of the settings.</summary>
public sealed class EbayTokens
{
    private readonly ConcurrentDictionary<string, (string Token, DateTime Until)> _tokens = new(StringComparer.Ordinal);

    public string? Get(string key, DateTime now) => _tokens.TryGetValue(key, out var t) && t.Until > now ? t.Token : null;

    public void Set(string key, string token, DateTime until) => _tokens[key] = (token, until);

    public void Forget(string key) => _tokens.TryRemove(key, out _);
}

/// <summary>
/// eBay through the official Sell APIs: the article is an inventory item (SKU = article number) with condition, aspects and pictures (uploaded to
/// eBay's picture service through the Media API), the offer a fixed price offer with the policies of the settings; publishing makes it a listing.
/// Ending withdraws the offer. Orders come from the Fulfillment API. The account is the one of the refresh token in the settings.
/// </summary>
public sealed class EbayAdapter(IHttpClientFactory http, ISettings settings, IEnumerable<IProductImages> images, EbayTokens tokens, IPlatformContext platform,
    TimeProvider clock, EbayConnect? connect = null) : IChannelAdapter
{
    public const string ClientName = "channels.ebay";

    public const string Scopes = "https://api.ebay.com/oauth/api_scope/sell.inventory https://api.ebay.com/oauth/api_scope/sell.fulfillment https://api.ebay.com/oauth/api_scope/sell.account";

    public ChannelKind Channel => ChannelKind.Ebay;

    private string? Get(string key) => settings.Get(ChannelsModule.ModuleId, key) is { Length: > 0 } v ? v.Trim() : null;

    private bool Sandbox => Get(ChannelsModule.Settings.EbaySandbox) == "true";

    private string ApiBase => Sandbox ? "https://api.sandbox.ebay.com" : "https://api.ebay.com";

    private string MediaBase => Sandbox ? "https://apim.sandbox.ebay.com" : "https://apim.ebay.com";

    private string Marketplace => Get(ChannelsModule.Settings.EbayMarketplace) ?? "EBAY_DE";

    private string Site => Marketplace == "EBAY_AT" ? "https://www.ebay.at" : "https://www.ebay.de";

    public bool IsConfigured => Missing is null;

    public string? Missing
    {
        get
        {
            var missing = new List<string>();
            if (Get(ChannelsModule.Settings.EbayClientId) is null) { missing.Add("App-ID"); }
            if (Get(ChannelsModule.Settings.EbayClientSecret) is null) { missing.Add("Cert-ID"); }
            if (Get(ChannelsModule.Settings.EbayRefreshToken) is null && connect is null) { missing.Add("Refresh-Token"); }
            if (Get(ChannelsModule.Settings.EbayLocation) is null) { missing.Add("Artikelstandort"); }
            if (Get(ChannelsModule.Settings.EbayPaymentPolicy) is null || Get(ChannelsModule.Settings.EbayReturnPolicy) is null
                || Get(ChannelsModule.Settings.EbayFulfillmentPolicy) is null)
            {
                missing.Add("Richtlinien");
            }

            return missing.Count == 0 ? null : "eBay: in den Einstellungen fehlt " + string.Join(", ", missing) + ".";
        }
    }

    /// <summary>The condition of eBay for a condition of MatBiz (the value list products.condition).</summary>
    public static string Condition(string? condition) => condition switch
    {
        null or "neu" => "NEW",
        "vorfuehr" or "b-ware" => "NEW_OTHER",
        "defekt" => "FOR_PARTS_OR_NOT_WORKING",
        _ => "USED_EXCELLENT",
    };

    public async Task<PublishResult> PublishAsync(Listing listing, AdText ad, CancellationToken ct)
    {
        if (ad.Price is not { } price)
        {
            return PublishResult.Failed("Der Artikel hat keinen Preis.");
        }

        var category = listing.ChannelCategory ?? Get(ChannelsModule.Settings.EbayCategory);
        if (category is null)
        {
            return PublishResult.Failed("eBay braucht eine Kategorie: am Angebot oder als Standard in den Einstellungen.");
        }

        // Pictures: uploaded to eBay once; the addresses are kept with the offer (SyncedImages holds "ids|urls").
        var imageKey = string.Join(',', ad.Images);
        var known = (listing.SyncedImages ?? "").Split('|');
        var urls = known.Length == 2 && known[0] == imageKey ? known[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList() : null;
        if (urls is null)
        {
            urls = [];
            if (images.FirstOrDefault() is { } source)
            {
                foreach (var id in ad.Images.Take(24))
                {
                    if (await UploadAsync(source, id, ct) is { } uploaded)
                    {
                        urls.Add(uploaded);
                    }
                }
            }
        }

        var aspects = new JsonObject();
        if (ad.Manufacturer is not null)
        {
            aspects["Marke"] = new JsonArray(ad.Manufacturer);
        }

        if (ad.ManufacturerNumber is not null)
        {
            aspects["Modell"] = new JsonArray(ad.ManufacturerNumber);
        }

        var product = new JsonObject
        {
            ["title"] = ad.Title,
            ["description"] = ad.Html,
            ["aspects"] = aspects,
            ["imageUrls"] = new JsonArray([.. urls.Select(u => (JsonNode)JsonValue.Create(u)!)]),
        };
        if (ad.Manufacturer is not null) { product["brand"] = ad.Manufacturer; }
        if (ad.ManufacturerNumber is not null) { product["mpn"] = ad.ManufacturerNumber; }
        if (ad.Gtin is not null) { product["ean"] = new JsonArray(ad.Gtin); }

        var item = new JsonObject
        {
            ["availability"] = new JsonObject { ["shipToLocationAvailability"] = new JsonObject { ["quantity"] = ad.Quantity } },
            ["condition"] = Condition(ad.Condition),
            ["product"] = product,
        };
        if (ad.Condition is not (null or "neu") && (ad.ConditionNote ?? ad.ConditionLabel) is { } conditionText)
        {
            item["conditionDescription"] = Cut(conditionText, 1000);
        }

        var sku = Uri.EscapeDataString(ad.Number);
        var put = await SendAsync(HttpMethod.Put, $"/sell/inventory/v1/inventory_item/{sku}", item, ct);
        if (put.Error is not null)
        {
            return PublishResult.Failed(put.Error);
        }

        var offer = new JsonObject
        {
            ["sku"] = ad.Number,
            ["marketplaceId"] = Marketplace,
            ["format"] = "FIXED_PRICE",
            ["availableQuantity"] = ad.Quantity,
            ["categoryId"] = category,
            ["listingDescription"] = ad.Html,
            ["merchantLocationKey"] = Get(ChannelsModule.Settings.EbayLocation),
            ["listingPolicies"] = new JsonObject
            {
                ["fulfillmentPolicyId"] = Get(ChannelsModule.Settings.EbayFulfillmentPolicy),
                ["paymentPolicyId"] = Get(ChannelsModule.Settings.EbayPaymentPolicy),
                ["returnPolicyId"] = Get(ChannelsModule.Settings.EbayReturnPolicy),
            },
            ["pricingSummary"] = new JsonObject { ["price"] = new JsonObject { ["value"] = price.ToString("0.00", CultureInfo.InvariantCulture), ["currency"] = "EUR" } },
        };

        var offerId = listing.ExternalId;
        if (offerId is null)
        {
            var created = await SendAsync(HttpMethod.Post, "/sell/inventory/v1/offer", offer, ct);
            if (created.Error is not null)
            {
                return PublishResult.Failed(created.Error);
            }

            offerId = created.Body?["offerId"]?.GetValue<string>();
            if (offerId is null)
            {
                return PublishResult.Failed("eBay hat kein Angebot zurückgegeben.");
            }
        }
        else
        {
            var updated = await SendAsync(HttpMethod.Put, $"/sell/inventory/v1/offer/{Uri.EscapeDataString(offerId)}", offer, ct);
            if (updated.Error is not null)
            {
                return PublishResult.Failed(updated.Error);
            }
        }

        string? url = listing.ExternalUrl;
        if (listing.Status != ListingStatus.Active)
        {
            var published = await SendAsync(HttpMethod.Post, $"/sell/inventory/v1/offer/{Uri.EscapeDataString(offerId)}/publish", null, ct);
            if (published.Error is not null)
            {
                return new PublishResult(offerId, null, published.Error) { SyncedImages = imageKey + "|" + string.Join(' ', urls) };
            }

            url = published.Body?["listingId"]?.GetValue<string>() is { } listingId ? $"{Site}/itm/{listingId}" : null;
        }

        return new PublishResult(offerId, url, null) { SyncedImages = imageKey + "|" + string.Join(' ', urls) };
    }

    public async Task<string?> EndAsync(Listing listing, CancellationToken ct)
    {
        var result = await SendAsync(HttpMethod.Post, $"/sell/inventory/v1/offer/{Uri.EscapeDataString(listing.ExternalId!)}/withdraw", null, ct);

        // An offer eBay no longer knows or that is no longer published is offline: done.
        return result.Status is HttpStatusCode.NotFound ? null : result.Error;
    }

    public async Task<IReadOnlyList<ExternalOrder>> FetchOrdersAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var result = new List<ExternalOrder>();
        var filter = Uri.EscapeDataString($"creationdate:[{sinceUtc:yyyy-MM-ddTHH:mm:ss.fffZ}..]");
        for (var offset = 0; offset < 1000; offset += 50)
        {
            var page = await SendAsync(HttpMethod.Get, $"/sell/fulfillment/v1/order?filter={filter}&limit=50&offset={offset}", null, ct);
            if (page.Error is not null)
            {
                throw new InvalidOperationException(page.Error);
            }

            var orders = page.Body?["orders"]?.AsArray() ?? [];
            foreach (var o in orders)
            {
                if (o is null || o["cancelStatus"]?["cancelState"]?.GetValue<string>() is "CANCELED")
                {
                    continue;
                }

                var shipTo = o["fulfillmentStartInstructions"]?.AsArray().FirstOrDefault()?["shippingStep"]?["shipTo"];
                var address = shipTo?["contactAddress"];
                var items = (o["lineItems"]?.AsArray() ?? []).Where(i => i is not null).Select(i =>
                {
                    var quantity = i!["quantity"]?.GetValue<decimal>() ?? 1m;
                    var total = Amount(i["lineItemCost"]);
                    return new ExternalOrderItem(null, i["sku"]?.GetValue<string>(), i["title"]?.GetValue<string>() ?? "Artikel", quantity,
                        quantity == 0 ? total : Math.Round(total / quantity, 2));
                }).ToList();
                result.Add(new ExternalOrder(
                    o["orderId"]!.GetValue<string>(),
                    DateTime.Parse(o["creationDate"]!.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                    shipTo?["fullName"]?.GetValue<string>() ?? o["buyer"]?["username"]?.GetValue<string>() ?? "eBay-Käufer",
                    shipTo?["email"]?.GetValue<string>(),
                    string.Join(' ', new[] { address?["addressLine1"]?.GetValue<string>(), address?["addressLine2"]?.GetValue<string>() }.Where(x => !string.IsNullOrWhiteSpace(x))),
                    address?["postalCode"]?.GetValue<string>(), address?["city"]?.GetValue<string>(), address?["countryCode"]?.GetValue<string>(),
                    Amount(o["pricingSummary"]?["total"]), Amount(o["pricingSummary"]?["deliveryCost"]),
                    o["pricingSummary"]?["total"]?["currency"]?.GetValue<string>() ?? "EUR", items));
            }

            if (orders.Count < 50)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>A picture through the Media API; the address of eBay's picture service, or null.</summary>
    private async Task<string?> UploadAsync(IProductImages source, long imageId, CancellationToken ct)
    {
        var file = await source.OpenAsync(imageId, ct);
        if (file is null || await TokenAsync(ct) is not { } token)
        {
            return null;
        }

        await using var content = file.Content;
        using var form = new MultipartFormDataContent();
        var stream = new StreamContent(content);
        stream.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType);
        form.Add(stream, "image", file.FileName);
        using var client = http.CreateClient(ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{MediaBase}/commerce/media/v1_beta/image/create_image_from_file") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode || response.Headers.Location is not { } location)
        {
            return null;
        }

        using var get = new HttpRequestMessage(HttpMethod.Get, location.IsAbsoluteUri ? location : new Uri(new Uri(MediaBase), location));
        get.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var image = await client.SendAsync(get, ct);
        return image.IsSuccessStatusCode && JsonNode.Parse(await image.Content.ReadAsStringAsync(ct))?["imageUrl"]?.GetValue<string>() is { } url ? url : null;
    }

    private sealed record Answer(HttpStatusCode Status, JsonNode? Body, string? Error);

    private async Task<Answer> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        var token = await TokenAsync(ct);
        if (token is null)
        {
            return new Answer(HttpStatusCode.Unauthorized, null, "eBay: keine gültige Anmeldung – unter Vertriebskanäle › eBay verbinden neu verbinden (oder App-Daten prüfen).");
        }

        using var client = http.CreateClient(ClientName);
        using var request = new HttpRequestMessage(method, ApiBase + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Accept-Language", "de-DE");
        request.Headers.Add("X-EBAY-C-MARKETPLACE-ID", Marketplace);

        // The Inventory API wants the language of the content on every write, also on a call without a body (publish, withdraw).
        if (method != HttpMethod.Get)
        {
            request.Content = body is null ? new StringContent("") : JsonContent.Create(body);
            if (body is null)
            {
                request.Content.Headers.ContentType = null;
            }

            request.Content.Headers.ContentLanguage.Add("de-DE");
        }

        using var response = await client.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        var node = string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        if (response.IsSuccessStatusCode)
        {
            return new Answer(response.StatusCode, node, null);
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            tokens.Forget(TokenKey);
        }

        var messages = node?["errors"]?.AsArray().Select(e => e?["longMessage"]?.GetValue<string>() ?? e?["message"]?.GetValue<string>()).Where(m => m is not null).ToList();
        return new Answer(response.StatusCode, node, $"eBay ({(int)response.StatusCode}): " + (messages is { Count: > 0 } ? string.Join("; ", messages) : Cut(text, 300)));
    }

    private string TokenKey => $"{platform.TenantId}:{Get(ChannelsModule.Settings.EbayClientId)}:{Sandbox}";

    private async Task<string?> TokenAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (tokens.Get(TokenKey, now) is { } cached)
        {
            return cached;
        }

        var clientId = Get(ChannelsModule.Settings.EbayClientId);
        var secret = Get(ChannelsModule.Settings.EbayClientSecret);
        var refresh = (connect is null ? null : await connect.RefreshTokenAsync(ct)) ?? Get(ChannelsModule.Settings.EbayRefreshToken);
        if (clientId is null || secret is null || refresh is null)
        {
            return null;
        }

        using var client = http.CreateClient(ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiBase + "/identity/v1/oauth2/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["scope"] = Scopes }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{secret}")));
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
        var token = json?["access_token"]?.GetValue<string>();
        if (token is null)
        {
            return null;
        }

        var seconds = json?["expires_in"]?.GetValue<int>() ?? 7200;
        tokens.Set(TokenKey, token, now.AddSeconds(Math.Max(60, seconds - 120)));
        return token;
    }

    private static decimal Amount(JsonNode? money)
        => decimal.TryParse(money?["value"]?.GetValue<string>(), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;

    private static string Cut(string text, int max) => text.Length > max ? text[..max] : text;
}
