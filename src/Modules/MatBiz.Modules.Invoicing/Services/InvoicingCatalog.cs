using System.Runtime.CompilerServices;
using System.Text.Json;
using MatBiz.Modules.Invoicing.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Invoicing.Services;

/// <summary>Keeps the read models of customers, articles and sales orders from their events (version 1); a later event wins, a repeated one changes nothing.</summary>
public sealed class InvoicingCatalog(InvoicingDbContext db) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object || Long(envelope.Data, "id") is not { } id)
        {
            return;
        }

        var data = envelope.Data;
        var deleted = envelope.Type.EndsWith(".deleted", StringComparison.Ordinal);
        if (envelope.Type.StartsWith("crm.customer.", StringComparison.Ordinal))
        {
            var row = await db.CustomerRef.FirstOrDefaultAsync(c => c.CustomerId == id, ct);
            if (row is null)
            {
                db.CustomerRef.Add(row = new CustomerRef { CustomerId = id });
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
                db.ProductRef.Add(row = new ProductRef { ProductId = id });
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
            row.IsDeleted = deleted;
            row.EventDate = envelope.OccurredUtc;
        }
        else if (envelope.Type.StartsWith("sales.order.", StringComparison.Ordinal))
        {
            var row = await db.OrderRef.FirstOrDefaultAsync(o => o.OrderId == id, ct);
            if (row is null)
            {
                db.OrderRef.Add(row = new OrderRef { OrderId = id });
            }
            else if (row.EventDate > envelope.OccurredUtc)
            {
                return;
            }

            row.Number = Text(data, "number") ?? row.Number;
            row.Status = Text(data, "status") ?? row.Status;
            row.CustomerId = Long(data, "customerId") ?? row.CustomerId;
            row.CustomerName = Text(data, "customerName") ?? row.CustomerName;
            row.CustomerReference = Text(data, "customerReference");
            row.NetTotal = Number(data, "netTotal") ?? row.NetTotal;
            if (data.TryGetProperty("lines", out var lines) && lines.ValueKind == JsonValueKind.Array)
            {
                row.LinesJson = lines.GetRawText();
            }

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

    private static long? Long(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v) ? v : null;
}

/// <summary>The tile of the dashboard: what customers still owe, and how much of it is overdue.</summary>
public sealed class InvoicingTile(InvoicingDbContext db, InvoicingService invoicing) : IDashboardTile
{
    public string? Permission => InvoicingModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var today = invoicing.Today;
        var open = db.Invoice.Where(i => i.Kind == InvoiceKind.Invoice && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid));
        var amount = await open.SumAsync(i => (decimal?)(i.GrossTotal - i.PaidAmount), ct) ?? 0;
        var overdue = await open.Where(i => i.DueDate < today).SumAsync(i => (decimal?)(i.GrossTotal - i.PaidAmount), ct) ?? 0;
        var note = overdue > 0 ? $"davon {Fmt.Money(overdue, invoicing.Currency)} überfällig" : "nichts überfällig";
        return new DashboardTileValue("Offene Forderungen", Fmt.Money(amount, invoicing.Currency), note, "receipt", "/invoicing?stand=offen", overdue > 0 ? "warn" : null, Order: 14);
    }
}

public sealed class InvoicingSearch(InvoicingDbContext db) : ISearchProvider
{
    public string Title => "Rechnungen";

    public string? Permission => InvoicingModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var pattern = SqlLike.Contains(text);
        var rows = await db.Invoice.AsNoTracking()
            .Where(i => (i.Number != null && EF.Functions.ILike(i.Number, pattern, "\\")) || EF.Functions.ILike(i.CustomerName, pattern, "\\")
                || (i.OrderNumber != null && EF.Functions.ILike(i.OrderNumber, pattern, "\\")))
            .OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id)
            .Take(max)
            .Select(i => new { i.Id, i.Kind, i.Number, i.CustomerName, i.Status })
            .ToListAsync(ct);
        return [.. rows.Select(i => new SearchHit($"{Labels.Of(i.Kind)} {i.Number ?? "(Entwurf)"}", i.CustomerName + " · " + Labels.Of(i.Status), "/invoicing/Details?id=" + i.Id, "receipt"))];
    }
}

public sealed class InvoicingExport(InvoicingDbContext db) : IExportSource
{
    public string Type => "invoicing.invoices";

    public string Label => "Rechnungen und Gutschriften";

    public string ModuleId => InvoicingModule.ModuleId;

    public string Permission => InvoicingModule.Permissions.Export;

    public IReadOnlyList<string> Columns { get; } = ["Art", "Nummer", "Status", "Datum", "Fällig", "Kundennummer", "Kunde", "Netto", "MwSt", "Brutto", "Bezahlt", "Offen", "Währung", "Auftrag"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        await foreach (var i in db.Invoice.AsNoTracking().Where(i => i.Number != null).OrderBy(i => i.Kind).ThenBy(i => i.Number).AsAsyncEnumerable().WithCancellation(ct))
        {
            yield return [Labels.Of(i.Kind), i.Number, Labels.Of(i), Fmt.Date(i.InvoiceDate), i.DueDate is { } d ? Fmt.Date(d) : null, i.CustomerNumber, i.CustomerName,
                i.NetTotal.ToString("0.00", de), i.VatTotal.ToString("0.00", de), i.GrossTotal.ToString("0.00", de), i.PaidAmount.ToString("0.00", de),
                InvoicingService.Open(i).ToString("0.00", de), i.Currency, i.OrderNumber];
        }
    }
}
