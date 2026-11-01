using System.Globalization;
using System.Text;
using MatBiz.Modules.Invoicing.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Invoicing.Services;

/// <summary>The settings of the DATEV export: the numbers of the tax adviser and the accounts the revenue goes to (SKR03 by default).</summary>
public sealed record DatevAccounts(string Consultant, string Client, int FiscalYearStartMonth, int AccountLength, string Debtor, string Revenue19, string Revenue7,
    string Revenue0, string RevenueMargin);

/// <summary>
/// The issued invoices and credit notes of a period as a DATEV "Buchungsstapel" (format EXTF, version 700, category 21) for the tax adviser: one
/// booking per invoice and VAT rate, the gross amount from the debtor to the revenue account of the rate; a credit note is booked the other way.
/// Revenue accounts are automatic accounts (VAT from the account), so no tax key is written. The file is Windows-1252, as DATEV expects.
/// </summary>
public sealed class DatevExport(InvoicingDbContext db, ISettings settings, TimeProvider clock)
{
    public const string FileEncoding = "windows-1252";

    public DatevAccounts Accounts => new(
        Get(InvoicingModule.Settings.DatevConsultant) ?? "",
        Get(InvoicingModule.Settings.DatevClient) ?? "",
        int.TryParse(Get(InvoicingModule.Settings.DatevFiscalYearStart), out var month) && month is >= 1 and <= 12 ? month : 1,
        int.TryParse(Get(InvoicingModule.Settings.DatevAccountLength), out var length) && length is >= 4 and <= 8 ? length : 4,
        Get(InvoicingModule.Settings.DatevDebtor) ?? "10000",
        Get(InvoicingModule.Settings.DatevRevenue19) ?? "8400",
        Get(InvoicingModule.Settings.DatevRevenue7) ?? "8300",
        Get(InvoicingModule.Settings.DatevRevenue0) ?? "8100",
        Get(InvoicingModule.Settings.DatevRevenueMargin) ?? "8200");

    /// <summary>What is missing for an export the tax adviser can read, or null.</summary>
    public string? Missing => Accounts is { Consultant.Length: > 0, Client.Length: > 0 } ? null
        : "Für den DATEV-Export fehlen Berater- und Mandantennummer (Administration › Module › Rechnungen › Einstellungen).";

    private string? Get(string key) => settings.Get(InvoicingModule.ModuleId, key) is { Length: > 0 } v ? v.Trim() : null;

    public async Task<(byte[] Content, int Bookings)> BuildAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var invoices = await db.Invoice.AsNoTracking().Include(i => i.Lines)
            .Where(i => i.Number != null && i.Status != InvoiceStatus.Draft && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .OrderBy(i => i.InvoiceDate).ThenBy(i => i.Number).ToListAsync(ct);
        var text = Build(invoices, from, to, Accounts, clock.GetUtcNow().UtcDateTime, out var bookings);
        System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return (System.Text.Encoding.GetEncoding(FileEncoding).GetBytes(text), bookings);
    }

    /// <summary>The file as text (lines end with CR LF).</summary>
    public static string Build(IReadOnlyList<Invoice> invoices, DateOnly from, DateOnly to, DatevAccounts a, DateTime now, out int bookings)
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        var fiscalStart = new DateOnly(from.Month >= a.FiscalYearStartMonth ? from.Year : from.Year - 1, a.FiscalYearStartMonth, 1);
        var sb = new StringBuilder();
        var header = new[]
        {
            "\"EXTF\"", "700", "21", "\"Buchungsstapel\"", "13", now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture), "", "\"MB\"", "\"MatBiz\"", "\"\"",
            a.Consultant, a.Client, fiscalStart.ToString("yyyyMMdd", CultureInfo.InvariantCulture), a.AccountLength.ToString(CultureInfo.InvariantCulture),
            from.ToString("yyyyMMdd", CultureInfo.InvariantCulture), to.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            Quote($"Rechnungen {from:dd.MM.yyyy}–{to:dd.MM.yyyy}", 30), "\"\"", "1", "0", "0", "\"EUR\"", "", "\"\"", "", "", "\"03\"", "", "", "\"\"", "\"\"",
        };
        sb.Append(string.Join(';', header)).Append("\r\n");
        sb.Append("Umsatz (ohne Soll/Haben-Kz);Soll/Haben-Kennzeichen;WKZ Umsatz;Kurs;Basis-Umsatz;WKZ Basis-Umsatz;Konto;Gegenkonto (ohne BU-Schlüssel);")
          .Append("BU-Schlüssel;Belegdatum;Belegfeld 1;Belegfeld 2;Skonto;Buchungstext\r\n");
        bookings = 0;
        foreach (var invoice in invoices)
        {
            foreach (var group in InvoicingService.VatGroups(invoice.Lines))
            {
                var gross = group.Net + group.Vat;
                if (gross == 0)
                {
                    continue;
                }

                var account = group.MarginScheme ? a.RevenueMargin : group.Rate switch { 19m => a.Revenue19, 7m => a.Revenue7, _ => a.Revenue0 };
                sb.Append(Math.Abs(gross).ToString("0.00", de)).Append(';')
                  .Append(gross > 0 ? "\"S\"" : "\"H\"").Append(';')
                  .Append("\"EUR\";;;;")
                  .Append(a.Debtor).Append(';')
                  .Append(account).Append(';')
                  .Append("\"\";")
                  .Append(invoice.InvoiceDate.ToString("ddMM", CultureInfo.InvariantCulture)).Append(';')
                  .Append(Quote(invoice.Number, 36)).Append(';')
                  .Append(Quote(invoice.CancelsNumber, 12)).Append(";;")
                  .Append(Quote($"{invoice.CustomerName}", 60))
                  .Append("\r\n");
                bookings++;
            }
        }

        return sb.ToString();
    }

    private static string Quote(string? text, int max)
    {
        var value = (text ?? "").Replace("\"", "\"\"", StringComparison.Ordinal).Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ');
        return "\"" + (value.Length > max ? value[..max] : value) + "\"";
    }
}
