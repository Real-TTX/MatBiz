using System.Runtime.CompilerServices;
using System.Text.Json;
using MatBiz.Modules.Sales.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Sales.Services;

/// <summary>
/// Keeps the read models of customers and articles from the events of crm and products (version 1): one row per record, a later event wins, an
/// older one that arrives late (or once more, when the events are delivered again) changes nothing.
/// </summary>
public sealed class SalesCatalog(SalesDbContext db) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object || !envelope.Data.TryGetProperty("id", out var idProperty)
            || !idProperty.TryGetInt64(out var id))
        {
            return;
        }

        var deleted = envelope.Type.EndsWith(".deleted", StringComparison.Ordinal);
        var data = envelope.Data;
        if (envelope.Type.StartsWith("crm.customer.", StringComparison.Ordinal))
        {
            var row = await db.CustomerRef.FirstOrDefaultAsync(c => c.CustomerId == id, ct);
            if (row is null)
            {
                row = new CustomerRef { CustomerId = id };
                db.CustomerRef.Add(row);
            }
            else if (row.EventDate > envelope.OccurredUtc)
            {
                return;
            }

            row.Number = Text(data, "number") ?? row.Number;
            row.Name = Text(data, "name") ?? row.Name;
            row.Status = Text(data, "status") ?? row.Status;
            row.Street = Text(data, "street");
            row.PostalCode = Text(data, "postalCode");
            row.City = Text(data, "city");
            row.Country = Text(data, "country");
            row.VatId = Text(data, "vatId");
            row.Group = Text(data, "group");
            row.Contacts = data.TryGetProperty("contacts", out var contacts) && contacts.ValueKind == JsonValueKind.Array && contacts.GetArrayLength() > 0
                ? contacts.GetRawText() : null;
            row.Addresses = data.TryGetProperty("addresses", out var addresses) && addresses.ValueKind == JsonValueKind.Array && addresses.GetArrayLength() > 0
                ? addresses.GetRawText() : null;
            row.IsDeleted = deleted;
            row.EventDate = envelope.OccurredUtc;
        }
        else if (envelope.Type.StartsWith("products.product.", StringComparison.Ordinal))
        {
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
            row.Status = Text(data, "status") ?? row.Status;
            row.Unit = Text(data, "unit") ?? row.Unit;
            row.SalesPrice = Number(data, "salesPrice");
            row.VatRate = Number(data, "vatRate") ?? row.VatRate;
            row.MarginScheme = data.TryGetProperty("marginScheme", out var margin) && margin.ValueKind == JsonValueKind.True;
            row.Prices = data.TryGetProperty("prices", out var prices) && prices.ValueKind == JsonValueKind.Array && prices.GetArrayLength() > 0 ? prices.GetRawText() : null;
            row.IsDeleted = deleted;
            row.EventDate = envelope.OccurredUtc;
        }
        else
        {
            return;
        }

        await db.SaveChangesAsync(ct);
    }

    private static string? Text(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static decimal? Number(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : null;
}

/// <summary>The tile of the dashboard: the value of the open quotes and how many orders are not done yet.</summary>
public sealed class SalesTile(SalesDbContext db, SalesService sales) : IDashboardTile
{
    public string? Permission => SalesModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var openQuotes = db.SalesDocument.Where(d => d.Kind == SalesKind.Quote && (d.Status == SalesStatus.Draft || d.Status == SalesStatus.Sent));
        var value = await openQuotes.SumAsync(d => (decimal?)d.NetTotal, ct) ?? 0;
        var quotes = await openQuotes.CountAsync(ct);
        var orders = await db.SalesDocument.CountAsync(d => d.Kind == SalesKind.Order && (d.Status == SalesStatus.Open || d.Status == SalesStatus.Confirmed), ct);
        return new DashboardTileValue("Offene Angebote (netto)", Fmt.Money(value, sales.Currency),
            $"{Ui.Plural(quotes, "Angebot", "Angebote")} · {Ui.Plural(orders, "Auftrag", "Aufträge")} in Arbeit", "receipt", "/sales?art=Quote&stand=offen", Order: 12);
    }
}

/// <summary>The global search finds quotes and orders by number, customer and customer reference.</summary>
public sealed class SalesSearch(SalesDbContext db) : ISearchProvider
{
    public string Title => "Angebote und Aufträge";

    public string? Permission => SalesModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var pattern = SqlLike.Contains(text);
        var rows = await db.SalesDocument.AsNoTracking()
            .Where(d => EF.Functions.ILike(d.Number, pattern, "\\") || EF.Functions.ILike(d.CustomerName, pattern, "\\")
                || (d.CustomerReference != null && EF.Functions.ILike(d.CustomerReference, pattern, "\\")))
            .OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.Id)
            .Take(max)
            .Select(d => new { d.Id, d.Kind, d.Number, d.CustomerName, d.Status })
            .ToListAsync(ct);
        return [.. rows.Select(d => new SearchHit($"{Labels.Of(d.Kind)} {d.Number}", d.CustomerName + " · " + Labels.Of(d.Status), "/sales/Details?id=" + d.Id,
            d.Kind == SalesKind.Quote ? "file-text" : "receipt"))];
    }
}

/// <summary>All quotes and orders of the tenant as a table (one row per document).</summary>
public sealed class SalesExport(SalesDbContext db) : IExportSource
{
    public string Type => "sales.documents";

    public string Label => "Angebote und Aufträge";

    public string ModuleId => SalesModule.ModuleId;

    public string Permission => SalesModule.Permissions.Export;

    public IReadOnlyList<string> Columns { get; } =
        ["Art", "Nummer", "Status", "Datum", "Kundennummer", "Kunde", "Referenz des Kunden", "Netto", "MwSt", "Brutto", "Währung", "Positionen"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        await foreach (var d in db.SalesDocument.AsNoTracking().OrderBy(d => d.Kind).ThenBy(d => d.Number)
            .Select(d => new { d.Kind, d.Number, d.Status, d.DocumentDate, d.CustomerNumber, d.CustomerName, d.CustomerReference, d.NetTotal, d.VatTotal, d.GrossTotal, d.Currency, Lines = d.Lines.Count })
            .AsAsyncEnumerable().WithCancellation(ct))
        {
            yield return [Labels.Of(d.Kind), d.Number, Labels.Of(d.Status), Fmt.Date(d.DocumentDate), d.CustomerNumber, d.CustomerName, d.CustomerReference,
                d.NetTotal.ToString("0.00", de), d.VatTotal.ToString("0.00", de), d.GrossTotal.ToString("0.00", de), d.Currency, d.Lines.ToString(de)];
        }
    }
}
