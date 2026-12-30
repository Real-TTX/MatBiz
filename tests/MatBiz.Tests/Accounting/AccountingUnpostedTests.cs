using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Accounting.AccountingFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Accounting;

/// <summary>What cannot be booked for certain waits with its reason (E-11): never silently wrong, never forgotten, never booked twice.</summary>
[Collection(AccountingCollection.Name)]
public sealed class AccountingUnpostedTests(AccountingFactory app)
{
    [DatabaseFact]
    public async Task A_tax_case_without_an_account_waits_and_is_booked_once_it_has_one()
    {
        var admin = await app.BooksAsync();
        var key = new LedgerTax(LedgerTaxRole.SaleTax, TaxCaseKeys.Taxable, 19m).Key;
        var rule = await app.RulesAsync(admin, r => r.GetAsync(key));
        await app.RulesAsync(admin, r => r.SaveAsync(key, new PostingRuleInput(null, rule.Revision)));
        var invoice = await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        Assert.Empty(await app.EntriesAsync(admin));
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal((LedgerGapCode.TaxAccountMissing, key, invoice.Id, 119m, true), (item.Code, item.Key, item.ReferenceId, item.Amount, item.CanRetry));
        Assert.Contains("19", item.Reason, StringComparison.Ordinal);

        // as long as nothing changed, another try books nothing, and the item is there once
        Assert.Equal(new RetryResultDto(0, 1), await app.UnpostedAsync(admin, u => u.RetryAsync(item.Id)));
        await app.SweepAsync(admin);
        Assert.Single(await app.OpenAsync(admin));

        rule = await app.RulesAsync(admin, r => r.GetAsync(key));
        await app.RulesAsync(admin, r => r.SaveAsync(key, new PostingRuleInput("1776", rule.Revision)));
        var tries = await Task.WhenAll(app.UnpostedAsync(admin, u => TryAsync(() => u.RetryAsync(item.Id))), app.UnpostedAsync(admin, u => TryAsync(() => u.RetryAllAsync())));
        Assert.Contains(1, tries);
        var entry = Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal([("10000", 119m), ("1776", -19m), ("8400", -100m)], Lines(entry));
        var done = (await app.UnpostedAsync(admin, u => u.FindAsync(item.Id)))!;
        Assert.Equal((UnpostedState.Booked, entry.Id), (done.State, done.EntryId));
        Assert.Equal("unposted_settled", await CodeAsync(() => app.UnpostedAsync(admin, u => u.RetryAsync(item.Id))));

        static async Task<int> TryAsync(Func<Task<RetryResultDto>> action)
        {
            try
            {
                return (await action()).Booked;
            }
            catch (Contracts.BizException ex) when (ex.Code == "unposted_settled")
            {
                return 0;
            }
        }
    }

    [DatabaseFact]
    public async Task What_waits_is_booked_by_the_daily_run_once_its_account_is_there()
    {
        var admin = await app.BooksAsync();
        await app.DatevAsync(admin, "Revenue~taxable~19~~", null);
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        Assert.Equal(LedgerGapCode.AccountMissing, Assert.Single(await app.OpenAsync(admin)).Code);
        await app.DatevAsync(admin, "Revenue~taxable~19~~", "8400");
        await app.SweepAsync(admin);
        Assert.Empty(await app.OpenAsync(admin));
        Assert.Single(await app.EntriesAsync(admin));
    }

    [DatabaseFact]
    public async Task An_account_that_is_switched_off_takes_nothing()
    {
        var admin = await app.BooksAsync();
        var account = (await app.AccountsAsync(admin, a => a.ByNumberAsync("8400")))!;
        await app.AccountsAsync(admin, a => a.SaveAsync(Input(account) with { IsActive = false }, account.Id));
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal((LedgerGapCode.AccountClosed, "8400"), (item.Code, item.Key));
        Assert.Equal("account_closed", await CodeAsync(() => app.JournalAsync(admin, j => j.PostAsync(Rent(1m, debit: "8400")))));
    }

    [DatabaseFact]
    public async Task What_nobody_can_know_is_never_booked_by_itself()
    {
        var admin = await app.BooksAsync();
        await app.VendorsAsync(admin);

        // another currency
        var dollars = await app.SellAsync(admin, 100m, change: d => d with { Currency = "USD", EInvoiceFormat = EInvoiceFormat.None });

        // a rest with tax in it that was written off
        var written = await app.SellAsync(admin, 100m);
        await app.PayAsync(admin, written.Id, 100m);
        await app.PayAsync(admin, async p => await p.WriteOffAsync(await ItemAsync(admin, written), new WriteOffInput(null, "Kulanz")));
        await app.DispatchAsync();

        var open = await app.OpenAsync(admin);
        Assert.Equal([LedgerGapCode.Currency, LedgerGapCode.WriteOffTax], open.Select(o => o.Code).Order());
        Assert.All(open, o => Assert.False(o.CanRetry));
        Assert.Equal(("USD", dollars.Id), (open.Single(o => o.Code == LedgerGapCode.Currency).Currency, open.Single(o => o.Code == LedgerGapCode.Currency).ReferenceId));
        foreach (var o in open)
        {
            Assert.Equal("by_hand", await CodeAsync(() => app.UnpostedAsync(admin, u => u.RetryAsync(o.Id))));
        }

        // the money of the invoice is booked all the same
        Assert.Equal((100m, 19m), (await app.BalanceOfAsync(admin, "1200"), await app.BalanceOfAsync(admin, "10000")));
        Assert.Equal(new RetryResultDto(0, 2), await app.UnpostedAsync(admin, u => u.RetryAllAsync()));

        // by hand: the entry settles it, and undoing the entry opens it again
        var rest = open.Single(o => o.Code == LedgerGapCode.WriteOffTax);
        var entry = await app.JournalAsync(admin, j => j.PostAsync(new PostingInput
        {
            EntryDate = Today, Text = "Forderungsverlust", UnpostedId = rest.Id, Lines = [new PostingLineInput("4900", 15.97m), new PostingLineInput("1776", 3.03m), new PostingLineInput("10000", 0m, 19m)],
        }));
        Assert.Equal(written.Id, entry.ReferenceId);
        Assert.Equal((UnpostedState.Booked, entry.Id), await StateAsync(admin, rest.Id));
        Assert.Equal("unposted_settled", await CodeAsync(() => app.JournalAsync(admin, j => j.PostAsync(Rent(19m) with { UnpostedId = rest.Id }))));
        await app.JournalAsync(admin, j => j.ReverseAsync(entry.Id));
        Assert.Equal((UnpostedState.Open, null), await StateAsync(admin, rest.Id));
    }

    [DatabaseFact]
    public async Task Something_set_aside_stays_so_until_somebody_opens_it_again()
    {
        var admin = await app.BooksAsync();
        await app.DatevAsync(admin, "Revenue~taxable~19~~", null);
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal("required", await CodeAsync(() => app.UnpostedAsync(admin, u => u.DismissAsync(item.Id, new DismissInput(" ", item.Revision)))));
        var aside = await app.UnpostedAsync(admin, u => u.DismissAsync(item.Id, new DismissInput("Im alten System gebucht", item.Revision)));
        Assert.Equal((UnpostedState.Dismissed, "Im alten System gebucht"), (aside.State, aside.Note));
        Assert.Equal(0, (await app.BooksOfAsync(admin)).Unposted);

        // neither the account, nor an event, nor the daily run brings it back
        await app.DatevAsync(admin, "Revenue~taxable~19~~", "8400");
        foreach (var told in await app.EnvelopesAsync(admin, "kernel", InvoicingEvents.InvoiceIssued))
        {
            await app.TellAsync(admin, told);
        }

        await app.SweepAsync(admin);
        Assert.Empty(await app.EntriesAsync(admin));
        await app.UnpostedAsync(admin, u => u.ReopenAsync(item.Id, aside.Revision));
        Assert.Equal(new RetryResultDto(1, 0), await app.UnpostedAsync(admin, u => u.RetryAsync(item.Id)));
        Assert.Single(await app.EntriesAsync(admin));
    }

    [DatabaseFact]
    public async Task An_automatic_entry_somebody_undid_comes_back_only_when_asked_for()
    {
        var admin = await app.BooksAsync();
        var invoice = await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        var entry = Assert.Single(await app.EntriesAsync(admin));
        await app.JournalAsync(admin, j => j.ReverseAsync(entry.Id));
        await app.SweepAsync(admin);
        Assert.Equal(new RetryResultDto(0, 1), await app.UnpostedAsync(admin, u => u.RetryAllAsync()));
        Assert.Equal(2, (await app.EntriesAsync(admin)).Count);
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal((LedgerGapCode.Reversed, invoice.Id), (item.Code, item.ReferenceId));

        Assert.Equal(new RetryResultDto(1, 0), await app.UnpostedAsync(admin, u => u.RetryAsync(item.Id)));
        var entries = await app.EntriesAsync(admin);
        Assert.Equal(3, entries.Count);
        Assert.Equal(119m, await app.BalanceOfAsync(admin, "10000"));

        // and once more
        await app.JournalAsync(admin, j => j.ReverseAsync(entries[2].Id));
        Assert.Single(await app.OpenAsync(admin));
        Assert.Equal(0m, await app.BalanceOfAsync(admin, "10000"));
    }

    [DatabaseFact]
    public async Task Accounts_of_another_chart_book_nothing()
    {
        var admin = await app.BooksAsync();
        await app.AsAsync(admin, sp => ((MatBiz.Tax.Business.DatevSettingsService)sp.GetService(typeof(MatBiz.Tax.Business.DatevSettingsService))!).ApplyTemplateAsync(DatevChart.Skr04));
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        Assert.Empty(await app.EntriesAsync(admin));
        Assert.Equal(LedgerGapCode.ChartDiffers, Assert.Single(await app.OpenAsync(admin)).Code);
        await app.AsAsync(admin, sp => ((MatBiz.Tax.Business.DatevSettingsService)sp.GetService(typeof(MatBiz.Tax.Business.DatevSettingsService))!).ApplyTemplateAsync(DatevChart.Skr03));
        Assert.Equal(new RetryResultDto(1, 0), await app.UnpostedAsync(admin, u => u.RetryAllAsync()));
    }

    [DatabaseFact]
    public async Task The_list_filters_by_state_and_a_credit_of_a_supplier_set_off_moves_no_money()
    {
        var admin = await app.BooksAsync();
        await app.VendorsAsync(admin);
        await app.BuyAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(7), Supply = InMay(7) });
        var second = await app.BuyAsync(admin, new SupplierPaper { Number = "A-2", Date = InMay(9), Supply = InMay(9) });
        var credit = await app.BuyAsync(admin, new SupplierPaper { Number = "G-1", TypeCode = "381", Preceding = "A-1", Date = InMay(8), Supply = InMay(8), Lines = [new PaperLine("Lautsprecher", 1m, 100m)] });
        await app.PayablesAsync(admin, p => p.OffsetAsync(credit.Id, new SupplierOffsetInput(second.Id, 119m)));
        await app.DispatchAsync();
        Assert.Equal((-238m - 238m + 119m, 0m), (await app.BalanceOfAsync(admin, "70000"), await app.BalanceOfAsync(admin, "1200")));
        Assert.Empty(await app.OpenAsync(admin));
        Assert.Equal(3, (await app.EntriesAsync(admin)).Count);
        Assert.Equal(0, (await app.UnpostedAsync(admin, u => u.ListAsync(new ListRequest { Filters = new Dictionary<string, string> { ["state"] = "Dismissed" } }))).Total);
    }

    [DatabaseFact]
    public async Task Trying_all_takes_what_was_undone_and_tried_before_but_nothing_a_person_set_aside()
    {
        var admin = await app.BooksAsync();
        var invoice = await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        await app.JournalAsync(admin, async j => await j.ReverseAsync(Assert.Single(await app.EntriesAsync(admin)).Id));
        await app.DatevAsync(admin, "Revenue~taxable~19~~", null);
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal(new RetryResultDto(0, 1), await app.UnpostedAsync(admin, u => u.RetryAsync(item.Id)));
        Assert.Equal(LedgerGapCode.AccountMissing, Assert.Single(await app.OpenAsync(admin)).Code);
        await app.DatevAsync(admin, "Revenue~taxable~19~~", "8400");

        // set aside after the list was read: the decision stands
        item = (await app.UnpostedAsync(admin, u => u.FindAsync(item.Id)))!;
        item = await app.UnpostedAsync(admin, u => u.DismissAsync(item.Id, new DismissInput("Test", item.Revision)));
        Assert.Equal(0, await AllAsync());
        await app.UnpostedAsync(admin, u => u.ReopenAsync(item.Id, item.Revision));
        Assert.Equal(new RetryResultDto(1, 0), await app.UnpostedAsync(admin, u => u.RetryAllAsync()));
        Assert.Equal((3, 119m), ((await app.EntriesAsync(admin)).Count, await app.BalanceOfAsync(admin, "10000")));
        Assert.Equal(0, await AllAsync());

        Task<int> AllAsync() => app.AsAsync(admin, async sp => await sp.GetRequiredService<Booker>().BookAsync(
            await sp.GetRequiredService<LedgerSources>().InvoicesAsync([invoice.Id], CancellationToken.None), Asked.ForAll, null, null, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task A_record_of_a_module_that_is_off_is_not_called_gone()
    {
        var admin = await app.BooksAsync();
        await app.VendorsAsync(admin);
        await app.DatevAsync(admin, OtherCosts, null);
        await app.BuyAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5) });
        await app.DispatchAsync();
        var item = Assert.Single(await app.OpenAsync(admin));
        await app.SwitchAsync(admin, ModuleIds.Purchasing, false);
        Assert.Equal("source_off", await CodeAsync(() => app.UnpostedAsync(admin, u => u.RetryAsync(item.Id))));
        await app.SwitchAsync(admin, ModuleIds.Purchasing, true);
        await app.DatevAsync(admin, OtherCosts, "4900");
        Assert.Equal(new RetryResultDto(1, 0), await app.UnpostedAsync(admin, u => u.RetryAsync(item.Id)));
    }

    [DatabaseFact]
    public async Task A_payment_over_two_invoices_stands_at_both()
    {
        var admin = await app.BooksAsync();
        var contact = await app.CustomerAsync(admin);
        var first = await app.SellAsync(admin, 100m, contact: contact);
        var second = await app.SellAsync(admin, 50m, contact: contact);
        await app.DispatchAsync();
        await app.DatevAsync(admin, "Money~~~~transfer", null);
        var (one, two) = (await ItemAsync(admin, first), await ItemAsync(admin, second));
        await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 178.50m, Method = "transfer", Allocations = [new AllocationInput(one, 119m), new AllocationInput(two, 59.50m)] }));
        await app.DispatchAsync();
        foreach (var id in new[] { first.Id, second.Id })
        {
            Assert.Equal(178.50m, Assert.Single(await app.UnpostedAsync(admin, u => u.OfRecordAsync(id))).Amount);
        }

        await app.DatevAsync(admin, "Money~~~~transfer", "1200");
        await app.UnpostedAsync(admin, u => u.RetryAllAsync());
        var payment = (await app.EntriesAsync(admin)).Single(e => e.Total == 178.50m);
        await app.JournalAsync(admin, j => j.ReverseAsync(payment.Id));
        foreach (var (id, own) in new[] { (first.Id, 119m), (second.Id, 59.50m) })
        {
            Assert.Equal([own, 178.50m, 178.50m], (await app.JournalAsync(admin, j => j.OfRecordAsync(id))).Select(e => e.Total));
        }
    }

    internal static LedgerAccountInput Input(LedgerAccountDto a) => new()
    {
        Number = a.Number, Name = a.Name, Type = a.Type, TaxRole = a.TaxRole, TaxCase = a.TaxCase, TaxPercent = a.TaxPercent, IsActive = a.IsActive, Revision = a.Revision,
    };

    private Task<Guid> ItemAsync(Kernel.Hosting.BizActor actor, DocumentDto document) => app.AsAsync(actor, async sp =>
        (await ((MatBiz.Payments.Business.OpenItemService)sp.GetService(typeof(MatBiz.Payments.Business.OpenItemService))!).ForDocumentAsync(document.Id))!.Item.Id);

    private async Task<(UnpostedState State, Guid? Entry)> StateAsync(Kernel.Hosting.BizActor actor, Guid id) =>
        (await app.UnpostedAsync(actor, u => u.FindAsync(id))) is { } item ? (item.State, item.EntryId) : throw new InvalidOperationException();
}
