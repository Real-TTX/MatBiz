using System.Runtime.CompilerServices;
using System.Text.Json;
using MatBiz.Modules.Purchasing.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Purchasing.Services;

/// <summary>
/// Keeps the read models of suppliers, their prices and the articles from the events of suppliers and products (version 1): a later event wins, an
/// older one (or one delivered again) changes nothing; a price without amount means the supplier no longer offers the article.
/// </summary>
public sealed class PurchasingCatalog(PurchasingDbContext db) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var data = envelope.Data;
        var deleted = envelope.Type.EndsWith(".deleted", StringComparison.Ordinal);
        switch (envelope.Type)
        {
            case "suppliers.price.changed":
                await PriceAsync(data, envelope.OccurredUtc, ct);
                break;
            case var t when t.StartsWith("suppliers.supplier.", StringComparison.Ordinal) && Long(data, "id") is { } supplierId:
                var supplier = await db.SupplierRef.FirstOrDefaultAsync(s => s.SupplierId == supplierId, ct);
                if (supplier is null)
                {
                    supplier = new SupplierRef { SupplierId = supplierId };
                    db.SupplierRef.Add(supplier);
                }
                else if (supplier.EventDate > envelope.OccurredUtc)
                {
                    return;
                }

                supplier.Number = Text(data, "number") ?? supplier.Number;
                supplier.Name = Text(data, "name") ?? supplier.Name;
                supplier.Status = Text(data, "status") ?? supplier.Status;
                supplier.Email = Text(data, "email");
                supplier.City = Text(data, "city");
                supplier.Country = Text(data, "country");
                supplier.Street = Text(data, "street");
                supplier.PostalCode = Text(data, "postalCode");
                supplier.CustomerAccount = Text(data, "customerAccount");
                supplier.ContactName = Text(data, "contactName");
                supplier.PaymentTermDays = (int?)Long(data, "paymentTermDays") ?? supplier.PaymentTermDays;
                supplier.IsDeleted = deleted;
                supplier.EventDate = envelope.OccurredUtc;
                break;
            case var t when t.StartsWith("products.product.", StringComparison.Ordinal) && Long(data, "id") is { } productId:
                var product = await db.ProductRef.FirstOrDefaultAsync(p => p.ProductId == productId, ct);
                if (product is null)
                {
                    product = new ProductRef { ProductId = productId };
                    db.ProductRef.Add(product);
                }
                else if (product.EventDate > envelope.OccurredUtc)
                {
                    return;
                }

                product.Number = Text(data, "number") ?? product.Number;
                product.Name = Text(data, "name") ?? product.Name;
                product.Status = Text(data, "status") ?? product.Status;
                product.Unit = Text(data, "unit") ?? product.Unit;
                product.VatRate = Number(data, "vatRate") ?? product.VatRate;
                product.IsDeleted = deleted;
                product.EventDate = envelope.OccurredUtc;
                break;
            default:
                return;
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task PriceAsync(JsonElement data, DateTime occurred, CancellationToken ct)
    {
        if (Long(data, "supplierId") is not { } supplierId || Long(data, "productId") is not { } productId)
        {
            return;
        }

        var row = await db.PriceRef.FirstOrDefaultAsync(p => p.SupplierId == supplierId && p.ProductId == productId, ct);
        if (row is not null && row.EventDate > occurred)
        {
            return;
        }

        if (Number(data, "price") is not { } price)
        {
            if (row is not null)
            {
                db.PriceRef.Remove(row);
            }

            return;
        }

        if (row is null)
        {
            row = new PriceRef { SupplierId = supplierId, ProductId = productId };
            db.PriceRef.Add(row);
        }

        row.Price = price;
        row.MinQuantity = Number(data, "minQuantity") ?? 1m;
        row.IsPreferred = data.TryGetProperty("isPreferred", out var p) && p.ValueKind == JsonValueKind.True;
        row.SupplierSku = Text(data, "supplierSku");
        row.EventDate = occurred;
    }

    private static string? Text(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static decimal? Number(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : null;

    private static long? Long(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v) ? v : null;
}

/// <summary>The tile of the dashboard: the value of what is ordered and not yet delivered, and how much is late.</summary>
public sealed class PurchasingTile(PurchasingDbContext db, PurchasingService purchasing) : IDashboardTile
{
    public string? Permission => PurchasingModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var today = purchasing.Today;
        var open = db.PurchaseOrder.Where(o => o.Status == PurchaseStatus.Ordered || o.Status == PurchaseStatus.PartiallyReceived);
        var value = await open.SumAsync(o => (decimal?)o.NetTotal, ct) ?? 0;
        var count = await open.CountAsync(ct);
        var late = await open.CountAsync(o => o.ExpectedDate < today, ct);
        return new DashboardTileValue("Bestellt, nicht geliefert", Fmt.Money(value, purchasing.Currency),
            late > 0 ? $"{Ui.Plural(count, "Bestellung", "Bestellungen")} · {Fmt.Integer(late)} überfällig" : Ui.Plural(count, "Bestellung", "Bestellungen"),
            "receipt", "/purchasing?stand=offen", late > 0 ? "warn" : null, Order: 32);
    }
}

public sealed class PurchasingSearch(PurchasingDbContext db) : ISearchProvider
{
    public string Title => "Bestellungen";

    public string? Permission => PurchasingModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var pattern = SqlLike.Contains(text);
        var rows = await db.PurchaseOrder.AsNoTracking()
            .Where(o => EF.Functions.ILike(o.Number, pattern, "\\") || EF.Functions.ILike(o.SupplierName, pattern, "\\")
                || (o.SupplierReference != null && EF.Functions.ILike(o.SupplierReference, pattern, "\\")))
            .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Id)
            .Take(max)
            .Select(o => new { o.Id, o.Number, o.SupplierName, o.Status })
            .ToListAsync(ct);
        return [.. rows.Select(o => new SearchHit("Bestellung " + o.Number, o.SupplierName + " · " + Labels.Of(o.Status), "/purchasing/Details?id=" + o.Id, "receipt"))];
    }
}

public sealed class PurchasingExport(PurchasingDbContext db) : IExportSource
{
    public string Type => "purchasing.orders";

    public string Label => "Bestellungen";

    public string ModuleId => PurchasingModule.ModuleId;

    public string Permission => PurchasingModule.Permissions.Export;

    public IReadOnlyList<string> Columns { get; } = ["Nummer", "Status", "Datum", "Liefertermin", "Lieferantennummer", "Lieferant", "Netto", "Brutto", "Währung"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        await foreach (var o in db.PurchaseOrder.AsNoTracking().OrderBy(o => o.Number).AsAsyncEnumerable().WithCancellation(ct))
        {
            yield return [o.Number, Labels.Of(o.Status), Fmt.Date(o.OrderDate), o.ExpectedDate is { } e ? Fmt.Date(e) : null, o.SupplierNumber, o.SupplierName,
                o.NetTotal.ToString("0.00", de), o.GrossTotal.ToString("0.00", de), o.Currency];
        }
    }
}
