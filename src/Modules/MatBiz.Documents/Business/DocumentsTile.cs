using MatBiz.Contracts.Home;
using MatBiz.Documents.Data;
using MatBiz.Kernel.Home;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Documents.Business;

/// <summary>
/// The tile <c>documents.overview</c> on "Heute" (K-18; port of generation 2's <c>DocumentTile</c>): how many documents the company has and how
/// many came in the last 30 days, with one query. It does not follow the period of the page: a filing place is a stock, not a flow.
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
            })
            .FirstOrDefaultAsync(ct);
        var count = figures?.Count ?? 0;
        var recent = figures?.Recent ?? 0;
        return new TileDto(Id, TileKind.Kpi, context.Text("documents.Tile.Overview"))
        {
            Icon = "folder",
            Href = "/documents",
            Kpi = new KpiTile(
                context.Number(count),
                Note: count == 0 ? context.Text("documents.Empty.Title") : context.Text("documents.Tile.Overview.Note", context.Number(recent), RecentDays))
            {
                RawValue = count,
            },
        };
    }
}
