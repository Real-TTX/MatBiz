using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Production.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Production.Business;

/// <summary>The orders as a kind of record (K-13): found by number and article.</summary>
internal sealed class ProductionOrderSource(IBizHost host, ProductionOrderService orders) : IRecordSource
{
    public string RecordType => ProductionNames.OrderRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await orders.FindAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await orders.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(ProductionModule.Read);

    private RecordSummaryDto Summary(ProductionOrderDto found) => new(
        new RecordRef(RecordType, found.Id),
        found.Number + " \u00b7 " + found.ItemName,
        found.Quantity.ToString("0.###", HomeClock.CultureOf(host.Actor.Language)) + " " + found.Unit + " \u00b7 " + Text.In(host.Actor.Language, "production.Status." + found.Status),
        ProductionModule.ProductionIcon);
}

/// <summary>The names of what the module adds to an article.</summary>
public static class ProductionTabs
{
    /// <summary>The key of the tab "St\u00fcckliste".</summary>
    public const string Bom = "production.bom";

    /// <summary>The key of the tab "Fertigung".</summary>
    public const string Orders = "production.orders";

    /// <summary>The kind of record of the module items.</summary>
    public const string ItemType = "items.item";
}

/// <summary>
/// The tabs at goods: what they are made of and go into, and the orders that make them. Whoever only reads sees the first where there is something to see, the second where
/// there is a bill or an order.
/// </summary>
internal sealed class ItemProductionTabs(IBizHost host, IItemReader items, BomService boms, ProductionOrderService orders) : IRecordTabs
{
    public string RecordType => ProductionTabs.ItemType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!host.Actor.Has(ProductionModule.Read) || await items.FindAsync(record.Id, ct) is not { Kind: ItemKind.Goods })
        {
            return [];
        }

        var (hasBom, uses) = await boms.OfItemAsync(record.Id, ct);
        var open = (await orders.SummaryAsync(record.Id, ct)).Open;
        RecordTabDto Tab(string key, string text, string icon, string page, int? count = null) =>
            new(key, Text.In(host.Actor.Language, text), icon, page + "?id=" + record.Id.ToString("D"), count);
        var tabs = new List<RecordTabDto>();
        if (hasBom || uses > 0 || boms.CanWrite)
        {
            tabs.Add(Tab(ProductionTabs.Bom, "production.Tab.Bom", ProductionModule.BomIcon, ProductionModule.ItemBomPage));
        }

        if (hasBom || open > 0 || await orders.AnyAsync(record.Id, ct))
        {
            tabs.Add(Tab(ProductionTabs.Orders, "production.Tab.Orders", ProductionModule.ProductionIcon, ProductionModule.ItemOrdersPage, open == 0 ? null : open));
        }

        return tabs;
    }
}

/// <summary>The open orders on "Heute" (K-18), and how many of them are late.</summary>
internal sealed class ProductionTile(ProductionOrderService orders) : ITile
{
    public string Id => "production.open";

    public string? Permission => ProductionModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 320;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var summary = await orders.SummaryAsync(null, ct);
        var note = summary.Overdue switch
        {
            0 => context.Text("production.Tile.Overdue.None"),
            1 => context.Text("production.Tile.Overdue.One"),
            _ => context.Text("production.Tile.Overdue", context.Number(summary.Overdue)),
        };
        return new TileDto(Id, TileKind.Kpi, context.Text("production.Tile.Open"))
        {
            Icon = ProductionModule.ProductionIcon,
            Href = ProductionModule.Pages + "?" + ProductionLists.StatusFilter + "=" + (summary.Overdue > 0 ? ProductionLists.Overdue : ProductionLists.Open),
            Kpi = new KpiTile(context.Number(summary.Open), Note: note) { RawValue = summary.Open },
        };
    }
}

/// <summary>The orders as a CSV file (K-21), as the list shows them.</summary>
internal sealed class ProductionExport(IBizHost host, ProductionOrderService orders) : IExportSource
{
    string IExportSource.Type => ProductionLists.Orders;

    public string LabelKey => "production.Title";

    public string Permission => ProductionModule.Read;

    public string? ListId => ProductionLists.Orders;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
    [
        "production.Column.Number", "production.Column.ItemNumber", "production.Column.Item", "production.Column.Quantity", "production.Column.Made", "production.Column.Unit",
        "production.Column.State", "production.Column.Start", "production.Column.Due", "production.Column.Completed",
    ]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var o in orders.ExportAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                o.Number, o.ItemNumber, o.ItemName, Number(o.Quantity), Number(o.CompletedQuantity), o.Unit, Text.In(host.Actor.Language, "production.Status." + o.Status),
                Day(o.PlannedStart), Day(o.DueDate), Day(o.CompletedDate),
            ];
        }
    }

    private static string Number(decimal quantity) => quantity.ToString("0.###", CultureInfo.InvariantCulture);

    private static string? Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Which numbers orders carry already, whatever pattern they had.</summary>
internal sealed class ProductionNumberUsage(ProductionDbContext db) : INumberUsage
{
    public string Range => ProductionModule.OrderRange;

    public Task<bool> AnyInUseAsync(IReadOnlyList<string> numbers, CancellationToken ct) =>
        db.ProductionOrder.IgnoreQueryFilters([Kernel.Data.BizDbContext.SoftDeleteFilter]).AnyAsync(o => numbers.Contains(o.Number), ct);
}
