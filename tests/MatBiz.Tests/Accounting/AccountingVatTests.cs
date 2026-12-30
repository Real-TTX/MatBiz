using System.Globalization;
using System.IO.Compression;
using System.Text;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax.Business;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using MatBiz.Tests.Used;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Accounting.AccountingFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Accounting;

/// <summary>The books, the return (S-01) and the export for DATEV (S-02) tell the same story of the same documents.</summary>
[Collection(AccountingCollection.Name)]
public sealed class AccountingVatTests(AccountingFactory app)
{
    private static readonly DateOnly June = new(2026, 6, 1);

    [DatabaseFact]
    public async Task The_vat_of_a_month_in_the_journal_is_the_tax_of_its_documents_and_of_the_return()
    {
        var admin = await app.BooksAsync();
        await FillAsync(admin);
        foreach (var (month, from) in new[] { (4, new DateOnly(2026, 4, 1)), (5, InMay(1)), (6, June) })
        {
            var vat = await app.ReportsAsync(admin, r => r.VatAsync(from, from.AddMonths(1).AddDays(-1)));
            var due = await app.AsAsync(admin, sp => sp.GetRequiredService<VatReturnService>().ComputeAsync(new TaxPeriod(2026, TaxPeriodKind.Month, month)));
            Assert.Equal((due.OutputTax, due.InputTax), (vat.SaleTax, vat.InputTax));
            Assert.Equal(vat.SaleTax - vat.InputTax, vat.Payable);
            Assert.Equal(0, vat.Unposted);
        }

        // rounded per rate as on the documents: three times 0.17 net at 19 % is 0.10 tax, not 0.09
        var cents = await app.ReportsAsync(admin, r => r.VatAsync(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)));
        var line = Assert.Single(cents.Lines);
        Assert.Equal((0.51m, 0.10m, 19m), (line.Base, line.Tax, line.Percent));

        // a tax by hand does not say what it is on: no net amount rather than one that does not fit
        await app.JournalAsync(admin, j => j.PostAsync(new PostingInput { EntryDate = new DateOnly(2026, 3, 8), Text = "Ware", Lines = [new PostingLineInput("3400", 200m), new PostingLineInput("1576", 38m), new PostingLineInput("1200", 0m, 238m)] }));
        cents = await app.ReportsAsync(admin, r => r.VatAsync(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)));
        Assert.Equal([(0.51m, 0.10m), (200m, 38m)], cents.Lines.Select(l => (l.Base, l.Tax)));
        await app.JournalAsync(admin, j => j.PostAsync(new PostingInput { EntryDate = new DateOnly(2026, 3, 9), Text = "Miete", Lines = [new PostingLineInput("4210", 100m), new PostingLineInput("1576", 19m), new PostingLineInput("1200", 0m, 119m)] }));
        cents = await app.ReportsAsync(admin, r => r.VatAsync(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)));
        Assert.Equal([(0.51m, 0.10m), (null, 57m)], cents.Lines.Select(l => (l.Base, l.Tax)));

        // the tax accounts have what the report says, and debit is credit over everything
        var balances = await app.ReportsAsync(admin, r => r.BalancesAsync(NewYear, new DateOnly(2026, 12, 31)));
        Assert.Equal(balances.Debit, balances.Credit);
        Assert.Equal(["10000", "70000"], balances.Accounts.TakeLast(2).Select(a => a.Number));
        Assert.Equal(0m, balances.Accounts.Sum(a => a.Closing));
        var year = await app.ReportsAsync(admin, r => r.VatAsync(NewYear, new DateOnly(2026, 12, 31)));
        var rules = (await app.RulesAsync(admin, r => r.ListAsync())).Where(r => r.Account is not null).Select(r => r.Account!).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(year.Payable, -balances.Accounts.Where(a => rules.Contains(a.Number)).Sum(a => a.Closing));
    }

    [DatabaseFact]
    public async Task Journal_and_datev_export_name_the_same_accounts_for_the_same_document()
    {
        var admin = await app.BooksAsync();
        await app.AsAsync(admin, sp => sp.GetRequiredService<DatevSettingsService>().SaveAsync(new DatevSettingsInput { Consultant = 1001, Client = 1 }));
        await FillAsync(admin);
        var export = await app.AsAsync(admin, sp => sp.GetRequiredService<DatevExportService>().CreateAsync(new DatevRange(NewYear, new DateOnly(2026, 6, 30))));
        var rows = await RowsAsync(admin, export.Id);
        var taxes = (await app.RulesAsync(admin, r => r.ListAsync())).Where(r => r.Account is not null).Select(r => r.Account!).ToHashSet(StringComparer.Ordinal);
        var journal = (await app.EntriesAsync(admin)).Where(e => e.ReferenceLabel is not null).GroupBy(e => e.ReferenceLabel!)
            .ToDictionary(g => g.Key, g => g.SelectMany(e => e.Lines).Select(l => l.Account).Where(a => !taxes.Contains(a)).Distinct().Order(StringComparer.Ordinal).ToList());

        // the record of a booking is its first reference (a supplier invoice: the number of the supplier)
        var exported = rows.GroupBy(r => r[10]).ToDictionary(g => g.Key, g => g.SelectMany(r => new[] { r[6], r[7] }).Distinct().Order(StringComparer.Ordinal).ToList());
        Assert.True(exported.Count >= 8, exported.Count.ToString(CultureInfo.InvariantCulture));
        var purchases = (await app.EntriesAsync(admin)).Where(e => e.ReferenceType is PurchasingDocuments.Invoice or PurchasingDocuments.CreditNote).ToList();
        foreach (var (reference, accounts) in exported)
        {
            var own = journal.TryGetValue(reference, out var found) ? found
                : [.. purchases.Where(e => e.Text.Contains(" " + reference + " ", StringComparison.Ordinal)).SelectMany(e => e.Lines).Select(l => l.Account).Where(a => !taxes.Contains(a)).Distinct().Order(StringComparer.Ordinal)];
            Assert.Equal((reference, string.Join(' ', accounts)), (reference, string.Join(' ', own)));
        }
    }

    [DatabaseFact]
    public async Task A_customer_with_a_number_of_its_own_has_it_in_both()
    {
        var admin = await app.SwitchedOnAsync();
        await app.AsAsync(admin, async sp =>
        {
            var settings = sp.GetRequiredService<DatevSettingsService>();
            await settings.SaveAsync(new DatevSettingsInput { Consultant = 1001, Client = 1, PartyMode = DatevPartyMode.Individual });
        });
        await app.SetUpAsync(admin);
        var contact = await app.CustomerAsync(admin);
        var invoice = await app.SellAsync(admin, 100m, contact: contact);
        await app.DispatchAsync();
        var number = (await app.AsAsync(admin, sp => sp.GetRequiredService<IDatevAccounts>().PartyAsync(contact, DatevRole.Debtor)))!;
        Assert.Equal(5, number.Length);
        Assert.Contains((number, 119m), Lines(Assert.Single(await app.OfAsync(admin, invoice.Id))));
        Assert.Equal("Caf\u00e9 Elbblick", (await app.AccountsAsync(admin, a => a.ByNumberAsync(number)))!.Name);
        await app.PayAsync(admin, invoice.Id, 119m);
        await app.DispatchAsync();
        Assert.Equal(0m, await app.BalanceOfAsync(admin, number));

        // the way of the numbers changes later: what an invoice opened is still settled where it stands
        var second = await app.SellAsync(admin, 100m, contact: contact);
        var third = await app.SellAsync(admin, 50m, contact: contact);
        await app.DispatchAsync();
        await app.AsAsync(admin, sp => sp.GetRequiredService<DatevSettingsService>().SaveAsync(new DatevSettingsInput { Consultant = 1001, Client = 1, PartyMode = DatevPartyMode.Collective }));
        await app.PayAsync(admin, second.Id, 119m);
        await app.CancelAsync(admin, third.Id);
        await app.DispatchAsync();
        Assert.Equal((0m, 0m), (await app.BalanceOfAsync(admin, number), await app.BalanceOfAsync(admin, "10000")));
    }

    [DatabaseFact]
    public async Task Sales_with_margin_tax_are_named_until_a_person_booked_their_tax()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync(requireVoucher: false));
        await app.SwitchAsync(admin, ModuleIds.Accounting, true);
        await app.SetUpAsync(admin);
        var piece = await app.SinglePieceAsync(admin, "Thorens TD 160", 500m, i => i with { IsUnique = true, PurchasePrice = 249m });
        await app.IssueAsync(admin, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [piece], d => d with { DocumentDate = InMay(4), SupplyDate = InMay(4), SupplyDateTo = null }));
        await app.DispatchAsync();
        await app.SweepAsync(admin);
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal((LedgerGapCode.MarginTax, false), (item.Code, item.CanRetry));
        Assert.Contains("Mai 2026", item.Text, StringComparison.Ordinal);
        Assert.Equal([("10000", 500m), ("8200", -500m)], Lines(Assert.Single(await app.EntriesAsync(admin))));
        Assert.True((await app.ReportsAsync(admin, r => r.VatAsync(InMay(1), InMay(31)))).HasMargin);
    }

    [DatabaseFact]
    public async Task The_sheet_of_an_account_runs_on_from_what_was_there_before()
    {
        var admin = await app.BooksAsync();
        await app.JournalAsync(admin, j => j.PostAsync(Rent(100m, new DateOnly(2026, 4, 1))));
        await app.JournalAsync(admin, j => j.PostAsync(Rent(20m, InMay(2))));
        await app.JournalAsync(admin, j => j.PostAsync(Rent(3m, InMay(2), credit: "4210", debit: "1200")));
        var bank = (await app.AccountsAsync(admin, a => a.ByNumberAsync("1200")))!;
        var sheet = (await app.ReportsAsync(admin, r => r.LedgerAsync(bank.Id, InMay(1), InMay(31))))!;
        Assert.Equal((-100m, 3m, 20m, -117m, 2), (sheet.Opening, sheet.Debit, sheet.Credit, sheet.Closing, sheet.Count));
        Assert.Equal([-120m, -117m], sheet.Lines.Select(l => l.Balance));
        Assert.Equal(2, (await app.ReportsAsync(admin, r => r.LedgerAsync(bank.Id, InMay(1), InMay(31), 1)))!.Count);
        Assert.Equal("period", await CodeAsync(() => app.ReportsAsync(admin, r => r.BalancesAsync(InMay(3), InMay(1)))));

        // the sum of all balances is zero in any time, also in one that begins in a later year
        var next = await app.ReportsAsync(admin, r => r.BalancesAsync(new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31)));
        Assert.Equal((0m, -117m), (next.Accounts.Sum(a => a.Closing), next.Accounts.Single(a => a.Number == "1200").Closing));
        Assert.DoesNotContain(next.Accounts, a => a.Number == "4210");
    }

    /// <summary>Some months of a company: every rate, a credit note, cash discount on both sides, purchases at home and in the EU, a supply before its invoice.</summary>
    private async Task FillAsync(BizActor admin)
    {
        await app.VendorsAsync(admin);
        var contact = await app.CustomerAsync(admin);
        await app.SellAsync(admin, new DateOnly(2026, 3, 3), contact, null, Line("Schraube", 1m, 0.17m), Line("Mutter", 1m, 0.17m), Line("Scheibe", 1m, 0.17m));
        await app.SellAsync(admin, 100m, new DateOnly(2026, 4, 8), contact);
        var may = await app.SellAsync(admin, InMay(4), contact, d => d with { CashDiscountPercent = 2m, CashDiscountDays = 10 }, Line("Beratung", 3m, 33.33m), Line("Fachbuch", 1m, 12.45m, rate: "reduced"));
        await app.PayAsync(admin, may.Id, 129.69m, 2.62m, InMay(12));
        var wrong = await app.SellAsync(admin, 77.77m, InMay(6), contact);
        await app.CancelAsync(admin, wrong.Id);
        await app.SellAsync(admin, 100m, Today, contact, d => d with { SupplyDate = InMay(29) });
        await app.SellAsync(admin, 400m, InMay(8), await app.FrenchAsync(admin), Case(TaxCaseKeys.IntraEuSupply));
        var bought = await app.BuyAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5), Lines = [new PaperLine("Kabel", 7m, 3.33m), new PaperLine("Buch", 1m, 9.99m, Percent: 7m)] });
        await app.PayablesAsync(admin, p => p.PayAsync(bought.Id, new SupplierPaymentInput { Amount = 20m, Method = "transfer", Date = InMay(20) }));
        await app.BuyAsync(admin, new SupplierPaper
        {
            Number = "F-1", Date = InMay(9), Supply = InMay(9), Seller = "Son et Lumiere", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new PaperLine("Lautsprecher", 1m, 333.33m, Percent: 0m, Category: "K")],
        });
        await app.DispatchAsync();
        var open = await app.OpenAsync(admin);
        Assert.True(open.Count == 0, string.Join(" ", open.Select(o => o.Code + " " + o.Key + " " + o.Text)));
    }

    private async Task<List<string[]>> RowsAsync(BizActor actor, Guid export)
    {
        await using var content = (await app.AsAsync(actor, sp => sp.GetRequiredService<DatevExportService>().FileAsync(export))).Content;
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy);
        using var zip = new ZipArchive(copy);
        List<string[]> rows = [];
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("EXTF_Buchungsstapel", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open(), CodePagesEncodingProvider.Instance.GetEncoding(1252)!, detectEncodingFromByteOrderMarks: false);
            rows.AddRange((await reader.ReadToEndAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(2).Select(l => l.Split(';').Select(c => c.Trim('"')).ToArray()));
        }

        return rows;
    }
}
