using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Modules;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Modules;

namespace MatBiz.Accounting.Business;

/// <summary>
/// The books of "Klangwerk" for its fiscal year: what the other parts of the demo sold, bought and paid is booked by itself; the opening balance, wages, rent, insurance and the bank's charges by hand, and
/// the VAT of each month is paid in the next one.
/// </summary>
internal sealed class AccountingDemo(ModuleSwitchService modules, BooksService books, JournalService journal, LedgerReportService reports) : IDemoData
{
    /// <summary>After everything that sells, buys and pays (295).</summary>
    public int Order => 600;

    public string Key => "accounting";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await modules.EnableAsync(ModuleIds.Accounting, withRequirements: true, ct);
        var state = await books.GetAsync(ct);
        if (state.IsSetUp || !state.Charts.Contains(DatevChart.Skr03))
        {
            return;
        }

        // early in a year the one before tells more
        var today = context.Today;
        var start = today.DayOfYear < 90 ? state.FiscalYearStart.AddYears(-1) : state.FiscalYearStart;
        await books.SaveAsync(new BooksInput { Chart = DatevChart.Skr03, BookFrom = start }, ct);
        var names = DatevCharts.Of(DatevChart.Skr03).Select(a => (a.Name, a.Account)).Concat(DatevCharts.LedgerOf(DatevChart.Skr03).Select(a => (a.Name, a.Account)))
            .GroupBy(a => a.Name).ToDictionary(g => g.Key, g => g.First().Account, StringComparer.Ordinal);
        PostingLineInput Debit(string name, decimal amount) => new(names[name], amount);
        PostingLineInput Credit(string name, decimal amount) => new(names[name], 0m, amount);
        Task BookAsync(DateOnly day, string text, params PostingLineInput[] lines) =>
            day > today ? Task.CompletedTask : journal.PostAsync(new PostingInput { EntryDate = day, Text = text, Lines = lines }, ct);

        await BookAsync(
            start, "Er\u00f6ffnungsbilanz", Debit("bank", 86_400m), Debit("cash", 500m), Credit("capital", 25_000m), Credit("profit", 61_900m));
        for (var month = start; month <= today && month < start.AddYears(2); month = month.AddMonths(1))
        {
            var name = month.ToString("MMMM yyyy", HomeClock.CultureOf("de"));
            await BookAsync(month.AddDays(1), "Miete Speicherstra\u00dfe " + name, Debit("rent", 2_000m), Debit("input19", 380m), Credit("bank", 2_380m));
            await BookAsync(month.AddDays(4), "Betriebshaftpflicht " + name, Debit("insurance", 89m), Credit("bank", 89m));
            if (month > start && (await reports.VatAsync(month.AddMonths(-1), month.AddDays(-1), ct)).Payable is not 0m and var vat)
            {
                await BookAsync(
                    month.AddDays(9), "Umsatzsteuer " + month.AddMonths(-1).ToString("MMMM yyyy", HomeClock.CultureOf("de")),
                    vat > 0m ? [Debit("vatPaid", vat), Credit("bank", vat)] : [Debit("bank", -vat), Credit("vatPaid", -vat)]);
            }

            await BookAsync(month.AddDays(26), "L\u00f6hne und Geh\u00e4lter " + name, Debit("wages", 7_850m), Credit("bank", 7_850m));
            await BookAsync(month.AddMonths(1).AddDays(-1), "Kontof\u00fchrung " + name, Debit("bankFees", 14.90m), Credit("bank", 14.90m));
        }
    }
}
