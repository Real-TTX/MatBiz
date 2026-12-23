using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>
/// What the stock is worth on "Heute" (K-18) and how many items are below their reorder level. Whoever may not see purchase prices gets the number of
/// items below their level instead of the value. It does not follow the period of the page: a stock is what is there now.
/// </summary>
internal sealed class StockTile(StockService stock) : ITile
{
    public string Id => "stock.value";

    public string? Permission => StockModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 300;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var summary = await stock.SummaryAsync(ct);
        var low = summary.BelowReorderLevel == 0
            ? context.Text("stock.Tile.Low.None")
            : context.Text(summary.BelowReorderLevel == 1 ? "stock.Tile.Low.One" : "stock.Tile.Low.Count", context.Number(summary.BelowReorderLevel));
        var onHand = context.Text("stock.Tile.OnHand", context.Number(summary.ItemsOnHand), context.Number(summary.TrackedItems));
        return new TileDto(Id, TileKind.Kpi, context.Text(summary.Value is null ? "stock.Tile.Low" : "stock.Tile.Value"))
        {
            Icon = StockModule.StockIcon,
            Href = summary.Value is null ? "/stock?" + StockLists.ShowFilter + "=" + StockLists.ShowLow : "/stock",
            Kpi = summary.Value is { } value
                ? new KpiTile(context.Money(value), Note: low) { RawValue = Domain.Rounding.Commercial(value) }
                : new KpiTile(context.Number(summary.BelowReorderLevel), Note: onHand) { RawValue = summary.BelowReorderLevel },
        };
    }
}

/// <summary>The tab "Bestand" at an item the stock keeps count of, for whoever may read stocks.</summary>
internal sealed class ItemStockTab(StockContext context) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "stock.item";

    /// <summary>The page of the tab (<c>?id=</c> the item).</summary>
    public const string Page = "/stock/Item";

    public string RecordType => StockModule.ItemType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return context.Actor.Has(StockModule.Read) && await context.Items.FindAsync(record.Id, ct) is { TracksStock: true }
            ? [new RecordTabDto(Key, Text.In(context.Actor.Language, "stock.Tab.Item"), StockModule.StockIcon, Page + "?id=" + record.Id.ToString("D"))]
            : [];
    }
}

/// <summary>The locations for links and the search (by code and name), for whoever may open one.</summary>
internal sealed class LocationSource(StockContext context) : IRecordSource
{
    public string RecordType => StockModule.LocationType;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        context.Actor.CompanyId is not null && context.Actor.Has(StockModule.Manage)
        && await context.Db.Location.AsNoTracking().Where(l => l.AppId == id).Select(l => new { l.Code, l.Name }).FirstOrDefaultAsync(ct) is { } found
            ? Summary(id, found.Code, found.Name)
            : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (context.Actor.CompanyId is null || !context.Actor.Has(StockModule.Manage) || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var pattern = SqlLike.Contains(text.Trim());
        var found = await context.Db.Location.AsNoTracking()
            .Where(l => EF.Functions.ILike(l.Code, pattern, SqlLike.Escape) || EF.Functions.ILike(l.Name, pattern, SqlLike.Escape))
            .OrderBy(l => l.Name).ThenBy(l => l.Id).Take(max).Select(l => new { l.AppId, l.Code, l.Name }).ToListAsync(ct);
        return [.. found.Select(l => Summary(l.AppId, l.Code, l.Name))];
    }

    private static RecordSummaryDto Summary(Guid id, string code, string name) => new(new RecordRef(StockModule.LocationType, id), name, code, "pin");
}

/// <summary>The stocktakes for links from the journal; the search finds them by the name of their location.</summary>
internal sealed class StocktakeSource(StockContext context) : IRecordSource
{
    public string RecordType => StockModule.StocktakeType;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        context.Actor.CompanyId is not null && context.Actor.Has(StockModule.Read)
        && await context.Db.Stocktake.AsNoTracking().Where(s => s.AppId == id).Select(s => new { s.CountDate, s.Location!.Name }).FirstOrDefaultAsync(ct) is { } found
            ? Summary(id, found.CountDate, found.Name)
            : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (context.Actor.CompanyId is null || !context.Actor.Has(StockModule.Read) || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var pattern = SqlLike.Contains(text.Trim());
        var found = await context.Db.Stocktake.AsNoTracking().Where(s => EF.Functions.ILike(s.Location!.Name, pattern, SqlLike.Escape))
            .OrderByDescending(s => s.CountDate).ThenByDescending(s => s.Id).Take(max).Select(s => new { s.AppId, s.CountDate, s.Location!.Name }).ToListAsync(ct);
        return [.. found.Select(s => Summary(s.AppId, s.CountDate, s.Name))];
    }

    private RecordSummaryDto Summary(Guid id, DateOnly day, string location) =>
        new(new RecordRef(StockModule.StocktakeType, id), Text.In(context.Actor.Language, "stock.Stocktake.Label", day), location, "list-checks");
}

/// <summary>
/// The stocks as a CSV file (K-21), a row for each item at each location as in the list. Cost and value are columns only for whoever may see purchase
/// prices.
/// </summary>
internal sealed class StockExport(StockService stock) : IExportSource
{
    string IExportSource.Type => StockLists.Levels;

    public string LabelKey => "stock.List.Levels";

    public string Permission => StockModule.Export;

    public string? ListId => StockLists.Levels;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct)
    {
        List<string> columns =
        [
            "stock.Column.Number", "stock.Column.Item", "stock.Column.Category", "stock.Column.Unit", "stock.Column.LocationCode", "stock.Column.Location",
            "stock.Column.OnHand", "stock.Column.Reserved", "stock.Column.Available", "stock.Column.Total", "stock.Column.Reorder",
        ];
        if (stock.SeesCosts)
        {
            columns.AddRange(["stock.Column.Cost", "stock.Column.Value"]);
        }

        return Task.FromResult<IReadOnlyList<string>>(columns);
    }

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        var costs = stock.SeesCosts;
        await foreach (var row in stock.ExportAsync(query ?? ListRequest.Default, ct))
        {
            List<string?> cells =
            [
                row.ItemNumber, row.ItemName, row.Category, row.Unit, row.LocationCode, row.LocationName,
                Number(row.OnHand), Number(row.Reserved), Number(row.Available), Number(row.TotalOnHand), Number(row.ReorderLevel),
            ];
            if (costs)
            {
                cells.AddRange([Money(row.AverageCost), Money(row.Value)]);
            }

            yield return cells;
        }
    }

    private static string? Number(decimal? quantity) => quantity?.ToString("0.###", CultureInfo.InvariantCulture);

    private static string? Money(decimal? amount) => amount is { } value ? Domain.Rounding.Commercial(value).ToString("0.00", CultureInfo.InvariantCulture) : null;
}
