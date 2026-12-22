using System.Globalization;
using MatBiz.Contracts.Home;
using MatBiz.Documents.Data;
using MatBiz.Kernel.Home;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Documents.Business;

/// <summary>
/// The tile <c>documents.overview</c> on "Heute" (K-18; port of generation 2's <c>DocumentTile</c>): how many documents the company has, how
/// much room their versions take and how many came in the last 30 days, with one query. It does not follow the period of the page: a filing
/// place is a stock, not a flow.
/// </summary>
internal sealed class DocumentsTile(DocumentsDbContext db) : ITile
{
    /// <summary>The days that count as new.</summary>
    public const int RecentDays = 30;

    public string Id => "documents.overview";

    public string? Permission => DocumentsModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 400;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var since = HomeClock.StartOfDayUtc(context.Today.AddDays(1 - RecentDays), context.TimeZone).UtcDateTime;
        var figures = await db.Document
            .GroupBy(d => 1)
            .Select(g => new
            {
                Count = g.Count(),
                Recent = g.Count(d => d.CreateDate >= since),
                Bytes = db.DocumentVersion.Sum(v => (long?)v.Size) ?? 0,
            })
            .FirstOrDefaultAsync(ct);
        var count = figures?.Count ?? 0;
        var recent = figures?.Recent ?? 0;
        var bytes = figures?.Bytes ?? 0;
        return new TileDto(Id, TileKind.Kpi, context.Text("documents.Tile.Overview"))
        {
            Icon = "file-text",
            Href = "/documents",
            Kpi = new KpiTile(
                context.Number(count),
                Note: context.Text("documents.Tile.Overview.Note", FileSizes.Format(bytes, context.Culture), context.Number(recent), RecentDays))
            {
                RawValue = count,
            },
        };
    }
}

/// <summary>A size in bytes as people read it (<c>1,2 MB</c>), in the language of a culture.</summary>
public static class FileSizes
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    /// <summary><paramref name="bytes"/> in the largest unit below 1024 of it, with one decimal from KB on.</summary>
    public static string Format(long bytes, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        double value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return (unit == 0 ? value.ToString("N0", culture) : value.ToString("N1", culture)) + "\u00a0" + Units[unit];
    }
}
