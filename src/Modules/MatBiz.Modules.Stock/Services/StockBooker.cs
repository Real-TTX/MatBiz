using System.Runtime.CompilerServices;
using System.Text.Json;
using MatBiz.Modules.Stock.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Stock.Services;

/// <summary>
/// Books the stock from the events of other modules (version 1): goods receipts of purchasing come in, completed sales orders go out, confirmed
/// orders reserve, cancelled ones release; completed production orders take the components out and book the article in; the articles come from
/// products (services are not kept in stock). Every event is booked once, also
/// when it is delivered again.
/// </summary>
public sealed class StockBooker(StockDbContext db, StockService stock, ISettings settings) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var data = envelope.Data;
        switch (envelope.Type)
        {
            case var t when t.StartsWith("products.product.", StringComparison.Ordinal):
                await ProductAsync(envelope, data, ct);
                break;
            case "purchasing.goods.received" when settings.Get(StockModule.ModuleId, StockModule.Settings.BookPurchasing) != "false":
                foreach (var item in Items(data))
                {
                    if (await IsGoodsAsync(item.ProductId, ct))
                    {
                        await stock.BookAsync(new Booking(item.ProductId, null, MovementKind.Receipt, item.Quantity, ParseDate(Text(data, "receiptDate")), "purchasing.order",
                            Long(data, "orderId"), Text(data, "orderNumber"), Text(data, "deliveryNote") is { } note ? "Lieferschein " + note : null, envelope.Id), allowNegative: true, ct);
                    }
                }

                break;
            case "sales.order.confirmed" when settings.Get(StockModule.ModuleId, StockModule.Settings.BookSales) != "false" && Long(data, "id") is { } confirmed:
                var reserve = new List<(long, decimal)>();
                foreach (var item in Items(data))
                {
                    if (await IsGoodsAsync(item.ProductId, ct))
                    {
                        reserve.Add((item.ProductId, item.Quantity));
                    }
                }

                await stock.ReserveAsync(confirmed, Text(data, "number") ?? "", reserve, ct);
                break;
            case "sales.order.completed" when settings.Get(StockModule.ModuleId, StockModule.Settings.BookSales) != "false" && Long(data, "id") is { } completed:
                await stock.ReleaseAsync(completed, ct);
                foreach (var item in Items(data))
                {
                    if (await IsGoodsAsync(item.ProductId, ct))
                    {
                        await stock.BookAsync(new Booking(item.ProductId, null, MovementKind.Issue, -item.Quantity, DateOnly.FromDateTime(Fmt.Local(envelope.OccurredUtc)),
                            "sales.order", completed, Text(data, "number"), Text(data, "customerName"), envelope.Id), allowNegative: true, ct);
                    }
                }

                break;
            case "production.order.completed" when settings.Get(StockModule.ModuleId, StockModule.Settings.BookProduction) != "false" && Long(data, "id") is { } produced:
                var date = ParseDate(Text(data, "completedDate")) ?? DateOnly.FromDateTime(Fmt.Local(envelope.OccurredUtc));
                foreach (var item in Items(data))
                {
                    if (await IsGoodsAsync(item.ProductId, ct))
                    {
                        await stock.BookAsync(new Booking(item.ProductId, null, MovementKind.Issue, -item.Quantity, date, "production.order", produced, Text(data, "number"),
                            "Verbrauch für " + Text(data, "productName"), envelope.Id), allowNegative: true, ct);
                    }
                }

                if (Long(data, "productId") is { } output && data.TryGetProperty("quantity", out var made) && made.ValueKind == JsonValueKind.Number && made.GetDecimal() > 0)
                {
                    await stock.BookAsync(new Booking(output, null, MovementKind.Receipt, made.GetDecimal(), date, "production.order", produced, Text(data, "number"), "Fertigung", envelope.Id),
                        allowNegative: true, ct);
                }

                break;
            case "sales.order.cancelled" when Long(data, "id") is { } cancelled:
                await stock.ReleaseAsync(cancelled, ct);
                break;
        }
    }

    private async Task ProductAsync(EventEnvelope envelope, JsonElement data, CancellationToken ct)
    {
        if (Long(data, "id") is not { } id)
        {
            return;
        }

        var row = await db.ProductRef.FirstOrDefaultAsync(p => p.ProductId == id, ct);
        if (row is null)
        {
            row = new ProductRef { ProductId = id };
            db.ProductRef.Add(row);
        }
        else if (row.EventDate > envelope.OccurredUtc)
        {
            return;
        }

        row.Number = Text(data, "number") ?? row.Number;
        row.Name = Text(data, "name") ?? row.Name;
        row.Unit = Text(data, "unit") ?? row.Unit;
        row.Kind = Text(data, "kind") ?? row.Kind;
        row.Status = Text(data, "status") ?? row.Status;
        row.IsDeleted = envelope.Type.EndsWith(".deleted", StringComparison.Ordinal);
        row.EventDate = envelope.OccurredUtc;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A service is not kept in stock; an article not known yet counts as goods (its event may still come).</summary>
    private async Task<bool> IsGoodsAsync(long productId, CancellationToken ct)
        => !await db.ProductRef.AnyAsync(p => p.ProductId == productId && p.Kind == "Service", ct);

    private static IEnumerable<(long ProductId, decimal Quantity)> Items(JsonElement data)
    {
        if (!data.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in items.EnumerateArray())
        {
            if (Long(item, "productId") is { } productId && item.TryGetProperty("quantity", out var q) && q.ValueKind == JsonValueKind.Number && q.GetDecimal() is var quantity and > 0)
            {
                yield return (productId, quantity);
            }
        }
    }

    private static DateOnly? ParseDate(string? text) => DateOnly.TryParseExact(text, "yyyy-MM-dd", out var d) ? d : null;

    private static string? Text(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static long? Long(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v) ? v : null;
}

/// <summary>The tile of the dashboard: how many articles are below their reorder point.</summary>
public sealed class StockTile(StockService stock) : IDashboardTile
{
    public string? Permission => StockModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var rows = stock.Rows();
        var low = await rows.CountAsync(r => r.MinQuantity != null && r.OnHand < r.MinQuantity, ct);
        var negative = await rows.CountAsync(r => r.OnHand < 0, ct);
        return new DashboardTileValue("Unter Meldebestand", Fmt.Integer(low), negative > 0 ? $"{Fmt.Integer(negative)} mit negativem Bestand" : "Artikel im Lager",
            "layers", "/stock?stand=knapp", low + negative > 0 ? "warn" : null, Order: 22);
    }
}

public sealed class StockExport(StockService stock) : IExportSource
{
    public string Type => "stock.levels";

    public string Label => "Lagerbestände";

    public string ModuleId => StockModule.ModuleId;

    public string Permission => StockModule.Permissions.Export;

    public IReadOnlyList<string> Columns { get; } = ["Artikelnummer", "Artikel", "Einheit", "Bestand", "Reserviert", "Verfügbar", "Meldebestand"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        foreach (var r in await stock.Rows().OrderBy(r => r.Number).ToListAsync(ct))
        {
            yield return [r.Number, r.Name, r.Unit, r.OnHand.ToString("0.###", de), r.Reserved.ToString("0.###", de), r.Available.ToString("0.###", de), r.MinQuantity?.ToString("0.###", de)];
        }
    }
}
