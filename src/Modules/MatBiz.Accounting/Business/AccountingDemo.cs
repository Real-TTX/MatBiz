using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Modules;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Modules;

namespace MatBiz.Accounting.Business;

/// <summary>
/// The books of "Klangwerk" for its fiscal year: what the other parts of the demo sold, bought and paid is booked by itself; the opening balance, the sales of the shop and its goods, wages, rent, insurance and the bank's charges by hand, and
/// the VAT of each month is paid in the next one.
/// </summary>
internal sealed class AccountingDemo(ModuleSwitchService modules, BooksService books, JournalService journal, LedgerReportService reports) : IDemoData
{
    /// <summary>What the shop took in each month, net.</summary>
    private static readonly decimal[] Shop = [21_400m, 18_900m, 20_300m, 17_800m, 16_900m, 15_200m, 14_700m, 16_100m, 19_500m, 22_600m, 27_900m, 34_800m];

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

            await BookAsync(month.AddDays(26), "L\u00f6hne und Geh\u00e4lter " + name, Debit("wages", 6_400m), Credit("bank", 6_400m));

            // the shop had a till of its own until the month before this one
            if (month.AddMonths(1) <= today)
            {
                var (sales, goods) = (Shop[month.Month - 1], Shop[month.Month - 1] * 0.45m);
                await BookAsync(month.AddDays(19), "Wareneingang Laden " + name, Debit("goods19", goods), Debit("input19", goods * 0.19m), Credit("bank", goods * 1.19m));
                await BookAsync(month.AddMonths(1).AddDays(-1), "Einnahmen Laden " + name, Debit("bank", sales * 1.19m), Credit("taxable19", sales), Credit("vat19", sales * 0.19m));
            }

            await BookAsync(month.AddMonths(1).AddDays(-1), "Kontof\u00fchrung " + name, Debit("bankFees", 14.90m), Credit("bank", 14.90m));
        }
    }
}
