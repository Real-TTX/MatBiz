using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Accounting.AccountingFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Accounting;

/// <summary>Setting the books up (E-11): the chart brings accounts once, a company without a chart begins with its own, and the module switched off books nothing.</summary>
[Collection(AccountingCollection.Name)]
public sealed class AccountingChartTests(AccountingFactory app)
{
    [DatabaseTheory]
    [InlineData(DatevChart.Skr03, "8400", "1776", "1576", "1200", "0800")]
    [InlineData(DatevChart.Skr04, "4400", "3806", "1406", "1800", "2900")]
    public async Task A_chart_brings_its_accounts_and_the_accounts_of_the_taxes_once(DatevChart chart, string sales, string tax, string input, string bank, string capital)
    {
        var admin = await app.SwitchedOnAsync();
        Assert.False((await app.BooksOfAsync(admin)).IsSetUp);
        var books = await app.SetUpAsync(admin, chart);
        Assert.Equal((true, chart, NewYear, true), (books.IsSetUp, books.Chart, books.BookFrom, books.AutoPost));
        var accounts = await AccountsAsync(admin);
        Assert.True(accounts.Count >= 18, accounts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(accounts.Count, accounts.Select(a => a.Number).Distinct().Count());
        Assert.All(accounts, a => Assert.DoesNotContain("accounting.", a.Name, StringComparison.Ordinal));
        foreach (var (number, type) in new[]
                 {
                     (sales, LedgerAccountType.Revenue), (tax, LedgerAccountType.Liability), (input, LedgerAccountType.Asset), (bank, LedgerAccountType.Asset), (capital, LedgerAccountType.Equity),
                 })
        {
            Assert.Equal((type, true, true), accounts.Where(a => a.Number == number).Select(a => (a.Type, a.IsSystem, a.IsActive)).Single());
        }

        var rules = await app.RulesAsync(admin, r => r.ListAsync());
        Assert.Equal(tax, rules.Single(r => r.Key == new LedgerTax(LedgerTaxRole.SaleTax, TaxCaseKeys.Taxable, 19m).Key).Account);
        Assert.Equal(input, rules.Single(r => r.Key == new LedgerTax(LedgerTaxRole.PurchaseTax, TaxCaseKeys.Input, 19m).Key).Account);

        // DATEV has the same chart from now on: there is one list
        Assert.Equal(chart, (await app.AsAsync(admin, sp => sp.GetRequiredService<IDatevAccounts>().SetAsync()))!.Chart);

        // once more, by two people at once, and after a pause: nothing is there twice
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => CodeAsync(() => app.SetUpAsync(admin, chart))));
        await app.SwitchAsync(admin, ModuleIds.Accounting, false);
        await app.SwitchAsync(admin, ModuleIds.Accounting, true);
        Assert.Equal(accounts.Select(a => a.Number), (await AccountsAsync(admin)).Select(a => a.Number));
        Assert.Equal("chart_fixed", await CodeAsync(() => app.SetUpAsync(admin, chart == DatevChart.Skr03 ? DatevChart.Skr04 : DatevChart.Skr03)));
    }

    [DatabaseFact]
    public async Task No_account_is_made_before_the_books_are_set_up_and_a_first_day_out_of_range_names_the_range()
    {
        var admin = await app.SwitchedOnAsync();
        Assert.Equal("not_set_up", await CodeAsync(() => app.AccountsAsync(admin, a => a.SaveAsync(new LedgerAccountInput { Number = "8400", Name = "Erl\u00f6se", Type = LedgerAccountType.Revenue }))));
        foreach (var day in new[] { new DateOnly(2010, 1, 1), new DateOnly(2028, 1, 1) })
        {
            var refused = await Assert.ThrowsAsync<Contracts.BizException>(() => app.SetUpAsync(admin, from: day));
            Assert.Equal(("book_from", "W\u00e4hle einen Tag zwischen 15.06.2016 und 15.06.2027."), (refused.Code, Kernel.Texts.Text.In("de", refused.TextKey, [.. refused.Args])));
        }

        await app.SetUpAsync(admin);
        Assert.Contains(await AccountsAsync(admin), a => a.Number == "8400");
    }

    [DatabaseFact]
    public async Task Two_people_who_set_up_at_once_make_one_chart()
    {
        var admin = await app.SwitchedOnAsync();
        var codes = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => CodeAsync(() => app.AsAsync(admin, sp =>
            sp.GetRequiredService<MatBiz.Accounting.Business.BooksService>().SaveAsync(new BooksInput { Chart = DatevChart.Skr03, BookFrom = NewYear })))));
        Assert.Contains(codes, c => c is null);
        var accounts = await AccountsAsync(admin);
        Assert.Equal(accounts.Count, accounts.Select(a => a.Number).Distinct().Count());
        Assert.Equal(1, await app.CountAsync(admin, "accounting.\"Books\""));
    }

    [DatabaseFact]
    public async Task Who_may_not_manage_taxes_does_not_take_a_chart_by_the_back_door()
    {
        var admin = await app.SwitchedOnAsync();
        var manager = TestActors.Person(admin.CompanyId!.Value, AccountingRights.Read, AccountingRights.Manage);
        Assert.False((await app.BooksOfAsync(manager)).CanTakeTemplate);
        Assert.Equal("tax_rights", await CodeAsync(() => app.AsAsync(manager, sp =>
            sp.GetRequiredService<MatBiz.Accounting.Business.BooksService>().SaveAsync(new BooksInput { Chart = DatevChart.Skr03, BookFrom = NewYear }))));
        Assert.False((await app.BooksOfAsync(admin)).IsSetUp);
        Assert.Equal(DatevChart.None, (await app.AsAsync(admin, sp => sp.GetRequiredService<DatevSettingsService>().GetAsync())).Chart);
    }

    [DatabaseTheory]
    [InlineData("AT")]
    [InlineData("CH")]
    public async Task A_company_outside_germany_begins_with_its_own_accounts(string country)
    {
        var admin = await app.SwitchedOnAsync(country);
        var books = await app.BooksOfAsync(admin);
        Assert.Equal((false, DatevChart.None), (books.HasCharts, Assert.Single(books.Charts)));
        Assert.Equal("chart_unknown", await CodeAsync(() => app.SetUpAsync(admin)));
        await app.SetUpAsync(admin, DatevChart.None);
        Assert.Empty(await AccountsAsync(admin));

        // nobody guesses an account for its invoices
        var invoice = await app.SellAsync(admin, 100m, change: d => d with { EInvoiceFormat = Contracts.Documents.EInvoiceFormat.None });
        await app.DispatchAsync();
        Assert.Empty(await app.EntriesAsync(admin));
        Assert.Equal(invoice.Id, Assert.Single(await app.OpenAsync(admin)).ReferenceId);

        foreach (var (number, name, type) in new[] { ("1000", "Kasse", LedgerAccountType.Asset), ("3000", "Ertrag", LedgerAccountType.Revenue) })
        {
            await app.AccountsAsync(admin, a => a.SaveAsync(new LedgerAccountInput { Number = number, Name = name, Type = type }));
        }

        await app.JournalAsync(admin, j => j.PostAsync(Rent(50m, debit: "1000", credit: "3000")));
        Assert.Equal(50m, (await app.ReportsAsync(admin, r => r.ResultAsync(NewYear, Today))).Result);
    }

    [DatabaseFact]
    public async Task Switched_off_nothing_is_booked_the_data_stay_and_switched_on_the_pause_is_booked()
    {
        var admin = await app.BooksAsync();
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        await app.SwitchAsync(admin, ModuleIds.Accounting, false);
        var pause = await app.SellAsync(admin, 200m);
        await app.PayAsync(admin, pause.Id, 238m);
        await app.DispatchAsync();
        Assert.Equal(1, await app.CountAsync(admin, "accounting.\"JournalEntry\""));
        await app.SwitchAsync(admin, ModuleIds.Accounting, true);
        var entries = await app.EntriesAsync(admin);
        Assert.Equal(3, entries.Count);
        Assert.Equal(119m, await app.BalanceOfAsync(admin, "10000"));
    }

    [DatabaseFact]
    public async Task An_account_with_entries_keeps_its_number_and_one_of_the_chart_is_not_deleted()
    {
        var admin = await app.BooksAsync();
        var own = await app.AccountsAsync(admin, a => a.SaveAsync(new LedgerAccountInput { Number = "4950", Name = "Beratung", Type = LedgerAccountType.Expense }));
        Assert.Equal("number_taken", await CodeAsync(() => app.AccountsAsync(admin, a => a.SaveAsync(new LedgerAccountInput { Number = "4950", Name = "Doppelt", Type = LedgerAccountType.Expense }))));
        Assert.Equal("number_invalid", await CodeAsync(() => app.AccountsAsync(admin, a => a.SaveAsync(new LedgerAccountInput { Number = "49A", Name = "Buchstabe", Type = LedgerAccountType.Expense }))));
        await app.JournalAsync(admin, j => j.PostAsync(Rent(10m, debit: "4950")));
        own = (await app.AccountsAsync(admin, a => a.FindAsync(own.Id)))!;
        Assert.True(own.IsUsed);
        Assert.Equal("account_used", await CodeAsync(() => app.AccountsAsync(admin, a => a.SaveAsync(AccountingUnpostedTests.Input(own) with { Type = LedgerAccountType.Revenue }, own.Id))));
        Assert.Equal("account_used", await CodeAsync(() => app.AccountsAsync(admin, async a =>
        {
            await a.DeleteAsync(own.Id, own.Revision);
            return true;
        })));
        Assert.Equal("Steuerberatung", (await app.AccountsAsync(admin, a => a.SaveAsync(AccountingUnpostedTests.Input(own) with { Name = "Steuerberatung" }, own.Id))).Name);

        async Task<string?> DeleteAsync(string number)
        {
            var account = (await app.AccountsAsync(admin, a => a.ByNumberAsync(number)))!;
            return await CodeAsync(() => app.AccountsAsync(admin, async a =>
            {
                await a.DeleteAsync(account.Id, account.Revision);
                return true;
            }));
        }

        Assert.Equal("account_system", await DeleteAsync("8400"));
        await app.AccountsAsync(admin, a => a.SaveAsync(new LedgerAccountInput { Number = "4951", Name = "Weg", Type = LedgerAccountType.Expense }));
        Assert.Null(await DeleteAsync("4951"));

        // the number of a deleted account is free again
        await app.AccountsAsync(admin, a => a.SaveAsync(new LedgerAccountInput { Number = "4951", Name = "Neu", Type = LedgerAccountType.Expense }));
    }

    private async Task<IReadOnlyList<LedgerAccountDto>> AccountsAsync(BizActor actor) => (await app.AccountsAsync(actor, a => a.ListAsync(new ListRequest { PageSize = 200 }))).Items;
}
