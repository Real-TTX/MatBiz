using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Modules.Channels.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Services;

/// <summary>A product of the shop and what MatBiz knows of it: linked to an offer, a matching article (same number or EAN), or new.</summary>
public sealed record ShopifyMatch(ShopifyProduct Product, Listing? Listing, ProductRef? Candidate);

/// <summary>
/// The first step away from keeping articles twice: the products of the Shopify shop are taken over once. A product whose SKU is an article number
/// or whose barcode is an EAN of MatBiz is linked to that article (an online offer, nothing is uploaded); any other becomes a new article (through
/// the module "products", with its pictures from Shopify's CDN) and is linked as well. From then on MatBiz keeps the article and Shopify gets it.
/// </summary>
public sealed partial class ShopifyImport(ChannelsDbContext db, ShopifyAdapter shopify, IEnumerable<IProductCatalog> catalog, IHttpClientFactory http, ChannelService channels,
    TimeProvider clock)
{
    public bool CanCreate => catalog.Any();

    public async Task<IReadOnlyList<ShopifyMatch>> MatchAsync(CancellationToken ct)
    {
        var products = await shopify.ProductsAsync(ct);
        var listings = await db.Listing.AsNoTracking().Where(l => l.Channel == ChannelKind.Shopify && l.ExternalId != null).ToListAsync(ct);
        var refs = await db.ProductRef.AsNoTracking().Where(p => !p.IsDeleted).ToListAsync(ct);
        var byNumber = refs.GroupBy(p => p.Number, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var byGtin = refs.Where(p => p.Gtin is not null).GroupBy(p => p.Gtin!).ToDictionary(g => g.Key, g => g.First());
        return [.. products.Select(p =>
        {
            var listing = listings.FirstOrDefault(l => l.ExternalId == p.Id);
            var candidate = listing is not null ? null
                : p.Sku is { Length: > 0 } sku && byNumber.TryGetValue(sku, out var bySku) ? bySku
                : p.Barcode is { Length: > 0 } barcode && byGtin.TryGetValue(barcode, out var byBarcode) ? byBarcode
                : null;
            return new ShopifyMatch(p, listing, candidate);
        })];
    }

    /// <summary>Links a Shopify product to an article: the offer is online with the product's id and address.</summary>
    public async Task<string?> LinkAsync(ShopifyProduct product, long productId, CancellationToken ct)
    {
        if (await db.Listing.AnyAsync(l => l.Channel == ChannelKind.Shopify && l.ExternalId == product.Id, ct))
        {
            return "Dieses Shopify-Produkt ist schon verknüpft.";
        }

        var listing = await db.Listing.FirstOrDefaultAsync(l => l.Channel == ChannelKind.Shopify && l.ProductId == productId, ct);
        if (listing is { Status: ListingStatus.Active or ListingStatus.Queued })
        {
            return "Dieser Artikel ist schon mit einem anderen Shopify-Produkt verknüpft.";
        }

        if (listing is null)
        {
            listing = new Listing { ProductId = productId, Channel = ChannelKind.Shopify };
            db.Listing.Add(listing);
        }

        listing.Status = ListingStatus.Active;
        listing.ExternalId = product.Id;
        listing.ExternalUrl = product.Url;
        listing.PublishedDate = clock.GetUtcNow().UtcDateTime;
        listing.EndedDate = null;
        listing.LastError = null;
        listing.NeedsUpdate = false;
        await db.SaveChangesAsync(ct);
        db.Publish(ChannelsModule.Events.ListingPublished, 1, await channels.PayloadAsync(listing, "aus Shopify übernommen", ct));
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Makes a new article of a Shopify product and links it. Returns the article number, or the reason it failed.</summary>
    public async Task<(string? Number, string? Error)> CreateAsync(ShopifyProduct product, CancellationToken ct)
    {
        if (catalog.FirstOrDefault() is not { } products)
        {
            return (null, "Das Modul Artikel ist ausgeschaltet.");
        }

        var images = new List<(Stream, string)>();
        foreach (var url in product.ImageUrls.Take(20))
        {
            if (await DownloadAsync(url, ct) is { } image)
            {
                images.Add(image);
            }
        }

        var result = await products.CreateAsync(new ProductDraft(product.Title, Text(product.DescriptionHtml), product.Price, product.Barcode, product.Vendor, null)
        {
            Images = images,
        }, ct);
        if (result.Id is not { } id)
        {
            return (null, string.Join(" ", result.Errors.Values));
        }

        return await LinkAsync(product, id, ct) is { } error ? (result.Number, error) : (result.Number, null);
    }

    /// <summary>A picture from Shopify's CDN (only https on cdn.shopify.com or a *.shopify.com host, at most 5 MB).</summary>
    private async Task<(Stream, string)?> DownloadAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !(uri.Host == "cdn.shopify.com" || uri.Host.EndsWith(".shopify.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".shopifycdn.com", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        using var client = http.CreateClient(ShopifyAdapter.ClientName);
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 5 * 1024 * 1024)
        {
            return null;
        }

        var buffer = new MemoryStream();
        await using (var body = await response.Content.ReadAsStreamAsync(ct))
        {
            var chunk = new byte[81920];
            int read;
            while ((read = await body.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > 5 * 1024 * 1024)
                {
                    await buffer.DisposeAsync();
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }
        }

        buffer.Position = 0;
        var name = Path.GetFileName(uri.AbsolutePath);
        return (buffer, string.IsNullOrEmpty(name) ? "bild" : name);
    }

    /// <summary>The HTML of a Shopify description as the simple text of MatBiz articles (paragraphs, lists, headings; everything else dropped).</summary>
    public static string? Text(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        var text = Heading().Replace(html, m => "\n\n## " + m.Groups[1].Value + "\n\n");
        text = ListItem().Replace(text, m => "\n- " + m.Groups[1].Value);
        text = Bold().Replace(text, m => "**" + m.Groups[2].Value + "**");
        text = Break().Replace(text, "\n");
        text = Block().Replace(text, "\n\n");
        text = Tag().Replace(text, "");
        text = WebUtility.HtmlDecode(text);
        text = Blank().Replace(text, "\n\n");
        text = string.Join('\n', text.Split('\n').Select(l => l.Trim()));
        return text.Trim() is { Length: > 0 } t ? t : null;
    }

    [GeneratedRegex(@"<h[1-6][^>]*>(.*?)</h[1-6]>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"<li[^>]*>(.*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ListItem();

    [GeneratedRegex(@"<(strong|b)>(.*?)</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Bold();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex Break();

    [GeneratedRegex(@"</?(p|div|ul|ol|table|tr)[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Block();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\n\s*\n(\s*\n)+")]
    private static partial Regex Blank();
}
