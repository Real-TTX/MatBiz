using MatBiz.Sdk.Contracts;

namespace MatBiz.Modules.Stock.Services;

/// <summary>The stock of an article for its page (<see cref="IProductStock"/>): the levels, and a count in the default warehouse as an inventory booking.</summary>
public sealed class ProductStockSource(StockService stock, IPlatformContext platform) : IProductStock
{
    public bool CanBook => platform.Has(StockModule.Permissions.Book);

    public async Task<ProductStockLevel?> OfAsync(long productId, CancellationToken ct = default)
    {
        if (await stock.RowAsync(productId, ct) is not { } row)
        {
            return null;
        }

        var levels = await stock.LevelsAsync(productId, ct);
        var main = levels.FirstOrDefault();
        return new ProductStockLevel(row.OnHand, row.Reserved, row.Available, main.Warehouse?.Name ?? "Hauptlager", main.Quantity);
    }

    public async Task<string?> CountAsync(long productId, decimal counted, string? note, CancellationToken ct = default)
    {
        if (!CanBook)
        {
            return "Für Lagerbuchungen fehlt das Recht „Lager buchen“.";
        }

        var (_, error) = await stock.CountAsync(productId, null, counted, note ?? "Bestand am Artikel gesetzt", ct);

        // "Nothing to book" is no failure here: the quantity is what was asked for.
        return error is "Der Bestand stimmt schon; es gibt nichts zu buchen." ? null : error;
    }
}
