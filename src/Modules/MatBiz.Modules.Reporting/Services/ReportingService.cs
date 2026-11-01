using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MatBiz.Modules.Reporting.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Reporting.Services;

/// <summary>The figures of one month.</summary>
public sealed record MonthFigures(int Month, decimal Revenue, decimal OrderIntake, decimal Payments);

/// <summary>A customer in the ranking: revenue, number of invoices, share of the total.</summary>
public sealed record CustomerFigures(string CustomerName, decimal Revenue, int Invoices, decimal Share);

/// <summary>The figures of a year: the totals, the twelve months, the best customers, the same totals a year before.</summary>
public sealed record YearReport(int Year, decimal Revenue, decimal OrderIntake, decimal Payments, int Invoices, decimal AverageInvoice,
    decimal PreviousRevenue, IReadOnlyList<MonthFigures> Months, IReadOnlyList<CustomerFigures> TopCustomers)
{
    /// <summary>The change of revenue against the year before, in percent (null without a year before).</summary>
    public decimal? Growth => PreviousRevenue == 0 ? null : Math.Round((Revenue - PreviousRevenue) / Math.Abs(PreviousRevenue) * 100m, 1);
}

/// <summary>Turns the events of invoicing and sales into facts (version 1), each event once.</summary>
public sealed class FactCollector(ReportingDbContext db) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object
            || await db.Fact.AnyAsync(f => f.EventId == envelope.Id, ct))
        {
            return;
        }

        var d = envelope.Data;
        var fact = envelope.Type switch
        {
            "invoicing.invoice.issued" => new Fact
            {
                Kind = FactKind.Revenue, FactDate = Date(d, "invoiceDate", envelope), Amount = Number(d, "netTotal"), Reference = Text(d, "number"),
            },
            "invoicing.payment.received" => new Fact
            {
                Kind = FactKind.Payment, FactDate = Date(d, "paymentDate", envelope), Amount = Number(d, "amount"), Reference = Text(d, "invoiceNumber"),
            },
            "sales.order.confirmed" => new Fact
            {
                Kind = FactKind.OrderIntake, FactDate = DateOnly.FromDateTime(Fmt.Local(envelope.OccurredUtc)), Amount = Number(d, "netTotal"), Reference = Text(d, "number"),
            },
            _ => null,
        };
        if (fact is null)
        {
            return;
        }

        fact.EventId = envelope.Id;
        fact.CustomerId = d.TryGetProperty("customerId", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt64(out var id) ? id : null;
        fact.CustomerName = Text(d, "customerName") ?? "";
        db.Fact.Add(fact);
        await db.SaveChangesAsync(ct);
    }

    private static DateOnly Date(JsonElement d, string name, EventEnvelope e)
        => DateOnly.TryParseExact(Text(d, name), "yyyy-MM-dd", out var date) ? date : DateOnly.FromDateTime(Fmt.Local(e.OccurredUtc));

    private static string? Text(JsonElement d, string name) => d.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static decimal Number(JsonElement d, string name) => d.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : 0m;
}

/// <summary>The reports of a year from the fact table.</summary>
public sealed class ReportingService(ReportingDbContext db, ISettings settings, TimeProvider clock)
{
    public DateOnly Today => Fmt.Today(clock);

    public string Currency => settings.Get("products", "currency") ?? "EUR";

    public Task<bool> HasFactsAsync(CancellationToken ct = default) => db.Fact.AnyAsync(ct);

    public async Task<YearReport> YearAsync(int year, CancellationToken ct = default)
    {
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        var facts = await db.Fact.AsNoTracking().Where(f => f.FactDate >= from && f.FactDate <= to).ToListAsync(ct);
        var previous = await db.Fact.AsNoTracking().Where(f => f.Kind == FactKind.Revenue && f.FactDate >= from.AddYears(-1) && f.FactDate <= to.AddYears(-1)).SumAsync(f => (decimal?)f.Amount, ct) ?? 0;
        decimal Sum(FactKind kind, Func<Fact, bool>? where = null) => facts.Where(f => f.Kind == kind && (where is null || where(f))).Sum(f => f.Amount);

        var months = Enumerable.Range(1, 12)
            .Select(m => new MonthFigures(m, Sum(FactKind.Revenue, f => f.FactDate.Month == m), Sum(FactKind.OrderIntake, f => f.FactDate.Month == m), Sum(FactKind.Payment, f => f.FactDate.Month == m)))
            .ToList();
        var revenue = Sum(FactKind.Revenue);
        var invoices = facts.Count(f => f.Kind == FactKind.Revenue && f.Amount > 0);
        var top = facts.Where(f => f.Kind == FactKind.Revenue)
            .GroupBy(f => f.CustomerName)
            .Select(g => new CustomerFigures(g.Key, g.Sum(f => f.Amount), g.Count(f => f.Amount > 0), revenue == 0 ? 0 : Math.Round(g.Sum(f => f.Amount) / revenue * 100m, 1)))
            .Where(c => c.Revenue != 0)
            .OrderByDescending(c => c.Revenue)
            .Take(10)
            .ToList();
        return new YearReport(year, revenue, Sum(FactKind.OrderIntake), Sum(FactKind.Payment), invoices, invoices == 0 ? 0 : Math.Round(revenue / invoices, 2), previous, months, top);
    }

    public static string MonthName(int month) => CultureInfo.GetCultureInfo("de-DE").DateTimeFormat.GetAbbreviatedMonthName(month);
}

/// <summary>The tile of the dashboard: the revenue of the year so far against the year before.</summary>
public sealed class RevenueTile(ReportingService reporting) : IDashboardTile
{
    public string? Permission => ReportingModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var report = await reporting.YearAsync(reporting.Today.Year, ct);
        var note = report.Growth is { } growth ? $"{(growth >= 0 ? "+" : "")}{growth.ToString("0.0", Fmt.Culture)} % zum Vorjahr" : $"{Fmt.Integer(report.Invoices)} Rechnungen";
        return new DashboardTileValue($"Umsatz {report.Year} (netto)", Fmt.Money(report.Revenue, reporting.Currency), note, "dashboard", "/reporting", Order: 6);
    }
}

public sealed class FactExport(ReportingDbContext db) : IExportSource
{
    public string Type => "reporting.facts";

    public string Label => "Kennzahlen (Einzelwerte)";

    public string ModuleId => ReportingModule.ModuleId;

    public string Permission => ReportingModule.Permissions.Export;

    public IReadOnlyList<string> Columns { get; } = ["Datum", "Art", "Kunde", "Beleg", "Betrag"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        await foreach (var f in db.Fact.AsNoTracking().OrderBy(f => f.FactDate).ThenBy(f => f.Id).AsAsyncEnumerable().WithCancellation(ct))
        {
            yield return [Fmt.Date(f.FactDate), Labels.Of(f.Kind), f.CustomerName, f.Reference, f.Amount.ToString("0.00", de)];
        }
    }
}

public static class Labels
{
    public static string Of(FactKind kind) => kind switch
    {
        FactKind.Revenue => "Umsatz",
        FactKind.OrderIntake => "Auftragseingang",
        _ => "Zahlungseingang",
    };
}
