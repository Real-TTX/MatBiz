using System.Globalization;
using System.Text;
using MatBiz.Modules.Channels.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Services;

/// <summary>
/// The articles as a file for the product import of the MatCMS shop (Shop › Import &amp; Export), until the shop has an API and becomes a channel of
/// its own (Phase 4c, H7). German notation (semicolon, decimal comma, BOM). The slug is the article number, so a later file updates the same
/// products. Single pieces sold on a channel get stock 0. Articles under the margin scheme are left out: the shop shows VAT on every price.
/// </summary>
public sealed class MatCmsExport(ChannelsDbContext db)
{
    public sealed record Result(byte[] Content, int Products, int LeftOut);

    public async Task<Result> BuildAsync(CancellationToken ct)
    {
        var products = await db.ProductRef.AsNoTracking().Where(p => !p.IsDeleted && p.Kind == "Goods").OrderBy(p => p.Number).ToListAsync(ct);
        var sold = (await db.Listing.AsNoTracking().Where(l => l.Status == ListingStatus.Sold).Select(l => l.ProductId).Distinct().ToListAsync(ct)).ToHashSet();
        var de = CultureInfo.GetCultureInfo("de-DE");
        var sb = new StringBuilder();
        sb.Append("slug;title;summary;description;price;compare;tax;sku;stock;active;category;seo_title;seo_description\r\n");
        var count = 0;
        var leftOut = 0;
        foreach (var p in products)
        {
            if (p.MarginScheme)
            {
                leftOut++;
                continue;
            }

            var price = ChannelService.FinalPrice(p);
            var title = p.Manufacturer is { Length: > 0 } maker && !p.Name.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? $"{maker} {p.Name}" : p.Name;
            var cells = new[]
            {
                p.Handle ?? ChannelService.ProductHandle(p), title, p.ShortDescription ?? "", p.Description is null ? "" : ChannelService.Html(p.Description),
                price?.ToString("0.00", de) ?? "", ChannelService.CompareFinal(p)?.ToString("0.00", de) ?? "", p.VatRate.ToString("0.##", de), p.Number,
                p.IsUnique ? (sold.Contains(p.ProductId) ? "0" : "1") : "",
                p.Status == "Active" && price is not null && !(p.IsUnique && sold.Contains(p.ProductId)) ? "ja" : "nein", p.Category ?? "",
                p.SeoTitle ?? "", p.SeoDescription ?? "",
            };
            sb.Append(string.Join(';', cells.Select(Cell))).Append("\r\n");
            count++;
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return new Result(bytes, count, leftOut);
    }

    /// <summary>A cell: quoted when needed; text that a spreadsheet would run as a formula gets a quote in front.</summary>
    private static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}
