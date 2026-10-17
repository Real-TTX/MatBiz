using System.Runtime.CompilerServices;
using System.Text.Json;
using MatBiz.Modules.Accounting.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Accounting.Services;

/// <summary>
/// Books the documents of the module "invoicing" from its events (version 1), each once:
/// an invoice is receivables (1400) to revenue (8400/8300/8100 by VAT rate) and output tax (1776/1771); a credit note the same the other way round;
/// a payment is bank (1200) to receivables. An event dated in a closed period is booked on the first open day.
/// </summary>
public sealed class InvoiceBooker(AccountingService accounting, ISettings settings) : IEventHandler
{
    private static readonly Dictionary<decimal, (string Revenue, string? Tax)> ByRate = new()
    {
        [19m] = ("8400", "1776"),
        [7m] = ("8300", "1771"),
        [0m] = ("8100", null),
    };

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object
            || settings.Get(AccountingModule.ModuleId, AccountingModule.Settings.BookInvoices) == "false")
        {
            return;
        }

        var data = envelope.Data;
        var posting = envelope.Type switch
        {
            "invoicing.invoice.issued" => Invoice(data, envelope.Id),
            "invoicing.payment.received" => Payment(data, envelope.Id),
            _ => null,
        };
        if (posting is null)
        {
            return;
        }

        if (accounting.ClosedUntil is { } closed && posting.Date <= closed)
        {
            posting = posting with { Date = closed.AddDays(1), Text = posting.Text + $" (Belegdatum {Fmt.Date(posting.Date)})" };
        }

        var (_, error) = await accounting.PostAsync(posting, ct: ct);
        if (error is not null)
        {
            throw new InvalidOperationException($"{envelope.Type} {envelope.Id}: {error}");
        }
    }

    private static Posting? Invoice(JsonElement data, Guid eventId)
    {
        if (Number(data, "grossTotal") is not { } gross || gross == 0 || !data.TryGetProperty("vat", out var vat) || vat.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var credit = gross < 0;
        var lines = new List<PostingLine> { Side(AccountingService.Receivables, gross, debit: true, credit) };
        foreach (var group in vat.EnumerateArray())
        {
            var rate = Number(group, "rate") ?? 19m;
            var accounts = ByRate.TryGetValue(rate, out var a) ? a : (Revenue: "8400", Tax: "1776");
            lines.Add(Side(accounts.Revenue, Number(group, "net") ?? 0, debit: false, credit));
            if (accounts.Tax is not null)
            {
                lines.Add(Side(accounts.Tax, Number(group, "vat") ?? 0, debit: false, credit));
            }
        }

        var number = Text(data, "number") ?? "";
        var kind = credit ? "Gutschrift" : "Rechnung";
        return new Posting(Date(data, "invoiceDate"), $"{kind} {number} {Text(data, "customerName")}".Trim(), lines, "invoicing.invoice", Long(data, "id"), number, eventId);
    }

    private static Posting? Payment(JsonElement data, Guid eventId)
    {
        if (Number(data, "amount") is not { } amount || amount <= 0)
        {
            return null;
        }

        var number = Text(data, "invoiceNumber") ?? "";
        return new Posting(Date(data, "paymentDate"), $"Zahlung {number} {Text(data, "customerName")}".Trim(),
            [new PostingLine(AccountingService.Bank, amount, 0), new PostingLine(AccountingService.Receivables, 0, amount)], "invoicing.invoice", Long(data, "invoiceId"), number, eventId);
    }

    /// <summary>A line on its side; a credit note (negative amounts) books the other side with the positive amount.</summary>
    private static PostingLine Side(string account, decimal amount, bool debit, bool credit)
    {
        var value = Math.Abs(amount);
        return debit ^ credit ? new PostingLine(account, value, 0) : new PostingLine(account, 0, value);
    }

    private static DateOnly Date(JsonElement data, string name) => DateOnly.TryParseExact(Text(data, name), "yyyy-MM-dd", out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow);

    private static string? Text(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static decimal? Number(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : null;

    private static long? Long(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v) ? v : null;
}

/// <summary>The tile of the dashboard: the profit of the current year and the VAT of the current month.</summary>
public sealed class AccountingTile(AccountingService accounting) : IDashboardTile
{
    public string? Permission => AccountingModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var today = accounting.Today;
        var year = await accounting.BalancesAsync(new DateOnly(today.Year, 1, 1), today, ct);
        var month = await accounting.BalancesAsync(new DateOnly(today.Year, today.Month, 1), today, ct);
        var profit = AccountingService.Profit(year);
        var vat = AccountingService.Vat(month);
        return new DashboardTileValue($"Ergebnis {today.Year}", Fmt.Money(profit.Profit), $"USt-Zahllast {today:MM/yyyy}: {Fmt.Money(vat.Payable)}", "layers",
            "/accounting/Reports", profit.Profit < 0 ? "warn" : null, Order: 50);
    }
}

/// <summary>The journal as a table: one row per line (date, number, account, debit, credit, text, document).</summary>
public sealed class JournalExport(AccountingDbContext db) : IExportSource
{
    public string Type => "accounting.journal";

    public string Label => "Buchungsjournal";

    public string ModuleId => AccountingModule.ModuleId;

    public string Permission => AccountingModule.Permissions.Export;

    public IReadOnlyList<string> Columns { get; } = ["Datum", "Buchungsnummer", "Konto", "Kontoname", "Soll", "Haben", "Buchungstext", "Beleg"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        await foreach (var l in db.JournalLine.AsNoTracking().Include(l => l.Entry).Include(l => l.Account)
            .OrderBy(l => l.Entry!.Number).ThenBy(l => l.Id).AsAsyncEnumerable().WithCancellation(ct))
        {
            yield return [Fmt.Date(l.Entry!.EntryDate), l.Entry.Number.ToString(de), l.Account!.Number, l.Account.Name,
                l.Debit == 0 ? null : l.Debit.ToString("0.00", de), l.Credit == 0 ? null : l.Credit.ToString("0.00", de), l.Entry.Text, l.Entry.ReferenceLabel];
        }
    }
}
