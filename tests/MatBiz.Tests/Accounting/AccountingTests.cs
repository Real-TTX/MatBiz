using System.Globalization;
using System.Net;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Events;
using Microsoft.Extensions.DependencyInjection;
using MatBiz.Tests.Client;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Accounting.AccountingFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Accounting;

/// <summary>What the books take: entries by hand, and what invoices, payments and suppliers bring by themselves. Every entry is checked for both sides (<see cref="AccountingFactory.EntriesAsync"/>).</summary>
[Collection(AccountingCollection.Name)]
public sealed class AccountingTests(AccountingFactory app)
{
    // ------------------------------------------------------------------------------------------------------------- by hand

    [DatabaseFact]
    public async Task An_entry_by_hand_must_balance_and_is_undone_by_a_reversal()
    {
        var admin = await app.BooksAsync();
        using var client = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, AccountingRights.Read, AccountingRights.Book));
        async Task RefusedAsync(PostingInput input, string code)
        {
            using var response = await client.PostJsonAsync(AccountingApi + "entries", input);
            await response.ProblemAsync(HttpStatusCode.UnprocessableEntity, code);
        }

        var rent = Rent(800m);
        await RefusedAsync(rent with { Lines = [rent.Lines[0], rent.Lines[1] with { Credit = 700m }] }, "not_balanced");
        await RefusedAsync(rent with { Lines = [rent.Lines[0] with { Account = "9999" }, rent.Lines[1]] }, "account_unknown");
        await RefusedAsync(rent with { Text = "  " }, "required");
        await RefusedAsync(rent with { Lines = [rent.Lines[0]] }, "too_few_lines");
        await RefusedAsync(rent with { Lines = [new PostingLineInput("4210", 800m, 800m), rent.Lines[1]] }, "both_sides");
        await RefusedAsync(rent with { Lines = [new PostingLineInput("4210", -800m), new PostingLineInput("1200", 0m, -800m)] }, "negative");
        await RefusedAsync(rent with { Lines = [new PostingLineInput("4210", 0.005m), new PostingLineInput("1200", 0m, 0.005m)] }, "too_fine");
        await RefusedAsync(rent with { EntryDate = Today.AddDays(400) }, "date_future");
        await RefusedAsync(rent with { EntryDate = NewYear.AddDays(-1) }, "before_start");
        Assert.Empty(await app.EntriesAsync(admin));

        var entry = await client.PostJsonAsync<PostingInput, JournalEntryDto>(AccountingApi + "entries", rent);
        Assert.Equal(("000001", 800m, EntrySource.Manual, true), (entry.Number, entry.Total, entry.Source, entry.CanReverse));
        Assert.Equal(-800m, (await app.ReportsAsync(admin, r => r.ResultAsync(NewYear, Today))).Result);

        var undone = await client.PostJsonAsync<object, JournalEntryDto>($"{AccountingApi}entries/{entry.Id}/reverse", new { });
        Assert.Equal(("000002", entry.Id), (undone.Number, undone.ReversesId));
        Assert.Equal([("1200", 800m), ("4210", -800m)], Lines(undone));
        Assert.Equal(0m, (await app.ReportsAsync(admin, r => r.ResultAsync(NewYear, Today))).Result);
        foreach (var (id, code) in new[] { (entry.Id, "already_reversed"), (undone.Id, "is_reversal") })
        {
            using var again = await client.PostJsonAsync($"{AccountingApi}entries/{id}/reverse", new { });
            await again.ProblemAsync(HttpStatusCode.UnprocessableEntity, code);
        }

        Assert.Equal(2, (await app.EntriesAsync(admin)).Count);
    }

    [DatabaseFact]
    public async Task An_entry_is_written_by_a_draft_line_by_line_and_a_double_click_books_once()
    {
        var admin = await app.BooksAsync();
        var draft = await app.JournalAsync(admin, j => j.SaveDraftAsync(new EntryDraftInput { EntryDate = Today, Text = "Miete Juni" }));
        var line = Guid.CreateVersion7();
        for (var i = 0; i < 2; i++)
        {
            var code = await CodeAsync(() => app.JournalAsync(admin, j => j.AddLineAsync(draft.Id, new EntryDraftLineInput { Id = line, Account = "4210", Debit = 800m })));
            Assert.True(code is null or "id_taken", code);
        }

        draft = (await app.JournalAsync(admin, j => j.DraftAsync(draft.Id)))!;
        Assert.Equal((1, 800m, false), (draft.Lines.Count, draft.Difference, draft.IsComplete));
        Assert.Equal("too_few_lines", await CodeAsync(() => app.JournalAsync(admin, j => j.PostDraftAsync(draft.Id))));
        draft = await app.JournalAsync(admin, j => j.AddLineAsync(draft.Id, new EntryDraftLineInput { Account = "1200", Credit = 700m }));
        Assert.Equal("not_balanced", await CodeAsync(() => app.JournalAsync(admin, j => j.PostDraftAsync(draft.Id))));
        draft = await app.JournalAsync(admin, j => j.ChangeLineAsync(draft.Id, draft.Lines[1].Id, new EntryDraftLineInput { Account = "1200", Credit = 800m, Revision = draft.Lines[1].Revision }));
        Assert.True(draft.IsComplete);

        // two clicks at once, and one a while later
        var posted = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => app.JournalAsync(admin, j => j.PostDraftAsync(draft.Id))));
        Assert.Equal(posted[0].Number, posted[1].Number);
        Assert.Equal(posted[0].Id, (await app.JournalAsync(admin, j => j.PostDraftAsync(draft.Id))).Id);
        Assert.Equal([("1200", -800m), ("4210", 800m)], Lines(Assert.Single(await app.EntriesAsync(admin))));
        Assert.Empty(await app.JournalAsync(admin, j => j.DraftsAsync()));
    }

    [DatabaseFact]
    public async Task Entries_written_at_the_same_time_get_numbers_without_a_gap_and_two_reversals_make_one()
    {
        var admin = await app.BooksAsync();
        var twice = Guid.CreateVersion7();
        await Task.WhenAll(Enumerable.Range(1, 6).Select(n => app.JournalAsync(admin, j => j.PostAsync(Rent(n))))
            .Concat(Enumerable.Range(0, 2).Select(_ => app.JournalAsync(admin, j => j.PostAsync(Rent(100m) with { Id = twice })))));
        var entries = await app.EntriesAsync(admin);
        Assert.Equal(7, entries.Count);

        var codes = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => CodeAsync(() => app.JournalAsync(admin, j => j.ReverseAsync(twice)))));
        Assert.Equal([null, "already_reversed", "already_reversed"], codes.Order(StringComparer.Ordinal));
        Assert.Equal(8, (await app.EntriesAsync(admin)).Count);
    }

    [DatabaseFact]
    public async Task Nothing_in_the_journal_can_be_changed_or_deleted_not_even_by_the_code_of_the_module()
    {
        var admin = await app.BooksAsync();
        var entry = await app.JournalAsync(admin, j => j.PostAsync(Rent(800m)));
        foreach (var change in new Action<MatBiz.Accounting.Models.JournalEntry>[] { e => e.Text = "anders", e => e.Lines[0].Debit = 1m })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.AsAsync(admin, async sp =>
            {
                var db = Get<MatBiz.Accounting.Data.AccountingDbContext>(sp);
                var row = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
                    Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.Include(db.JournalEntry, e => e.Lines), e => e.AppId == entry.Id);
                change(row);
                await db.SaveChangesAsync();
            }));
        }

        Assert.Equal("Miete", Assert.Single(await app.EntriesAsync(admin)).Text);

        static T Get<T>(IServiceProvider sp)
            where T : notnull => (T)sp.GetService(typeof(T))!;
    }

    // ------------------------------------------------------------------------------------------------------------- customers

    [DatabaseFact]
    public async Task Invoices_and_payments_are_booked_and_the_report_shows_profit_and_vat()
    {
        var admin = await app.BooksAsync();
        var paid = await app.SellAsync(admin, null, null, null, Line("Beratung", 1m, 1000m), Line("Fachbuch", 1m, 100m, rate: "reduced"));
        var cancelled = await app.SellAsync(admin, null, null, null, Line("Beratung", 1m, 1000m), Line("Fachbuch", 1m, 100m, rate: "reduced"));
        var payment = await app.PayAsync(admin, paid.Id, 1297m);
        await app.CancelAsync(admin, cancelled.Id);
        await app.DispatchAsync();

        var entries = await app.EntriesAsync(admin);
        Assert.Equal(4, entries.Count);
        var invoice = entries.Single(e => e.ReferenceId == paid.Id && e.Text.StartsWith("Rechnung", StringComparison.Ordinal));
        Assert.Equal([("10000", 1297m), ("1771", -7m), ("1776", -190m), ("8300", -100m), ("8400", -1000m)], Lines(invoice));
        Assert.Equal((EntrySource.Automatic, paid.Number, InvoicingDocuments.Invoice), (invoice.Source, invoice.ReferenceLabel, invoice.ReferenceType));
        Assert.Equal([("10000", -1297m), ("1200", 1297m)], Lines(entries.Single(e => e.ReferenceId == paid.Id && e.Id != invoice.Id)));
        var credit = Assert.Single(await app.CreditNotesAsync(admin, cancelled.Id));
        Assert.Equal([("10000", -1297m), ("1771", 7m), ("1776", 190m), ("8300", 100m), ("8400", 1000m)], Lines(Assert.Single(await app.OfAsync(admin, credit.Id))));

        // every event once more, in the wrong order and from two workers at once: nothing is booked twice
        var events = (await app.EnvelopesAsync(admin, "payments", PaymentsEvents.PaymentRecorded)).Concat(await app.EnvelopesAsync(admin, "kernel", InvoicingEvents.InvoiceIssued, InvoicingEvents.CreditNoteIssued))
            .Concat(await app.EnvelopesAsync(admin, "invoicing", InvoicingEvents.InvoiceIssued, InvoicingEvents.CreditNoteIssued)).ToList();
        Assert.True(events.Count >= 4, events.Count.ToString(CultureInfo.InvariantCulture));
        await Task.WhenAll(events.Concat(events).Reverse().Select(e => app.TellAsync(admin, e)));
        await app.SweepAsync(admin);
        Assert.Equal(4, (await app.EntriesAsync(admin)).Count);
        Assert.Empty(await app.OpenAsync(admin));

        var result = await app.ReportsAsync(admin, r => r.ResultAsync(NewYear, Today));
        Assert.Equal((1100m, 0m, 1100m), (result.Revenue, result.Expense, result.Result));
        Assert.Equal(197m, (await app.ReportsAsync(admin, r => r.VatAsync(NewYear, Today))).Payable);
        Assert.Equal(0m, await app.BalanceOfAsync(admin, "10000"));
        Assert.Equal(1297m, await app.BalanceOfAsync(admin, "1200"));
        Assert.Equal(PaymentKind.Receipt, payment.Kind);
    }

    [DatabaseFact]
    public async Task A_payment_that_comes_before_its_invoice_books_both_and_two_workers_book_it_once()
    {
        var admin = await app.BooksAsync();
        var invoice = await app.SellAsync(admin, 100m);
        await app.PayAsync(admin, invoice.Id, 119m);
        var told = Assert.Single(await app.EnvelopesAsync(admin, "payments", PaymentsEvents.PaymentRecorded));
        await Task.WhenAll(app.TellAsync(admin, told), app.TellAsync(admin, told), app.TellAsync(admin, told));
        var entries = await app.EntriesAsync(admin);
        Assert.Equal(2, entries.Count);
        Assert.StartsWith("Rechnung", entries[0].Text, StringComparison.Ordinal);
        await app.DispatchAsync();
        Assert.Equal(2, (await app.EntriesAsync(admin)).Count);
        Assert.Equal(0m, await app.BalanceOfAsync(admin, "10000"));
    }

    [DatabaseFact]
    public async Task Part_payments_cash_discount_and_a_reversal_leave_exactly_what_is_open()
    {
        var admin = await app.BooksAsync();
        var invoice = await app.SellAsync(admin, null, null, d => d with { CashDiscountPercent = 2m, CashDiscountDays = 10 }, Line("Beratung", 1m, 1000m), Line("Fachbuch", 1m, 100m, rate: "reduced"));
        var parts = await app.SellAsync(admin, 100m);
        await app.PayAsync(admin, parts.Id, 50m);
        await app.DispatchAsync();
        Assert.Equal((1297m + 69m, 50m), (await app.BalanceOfAsync(admin, "10000"), await app.BalanceOfAsync(admin, "1200")));
        await app.PayAsync(admin, parts.Id, 69m);
        var rest = await app.PayAsync(admin, invoice.Id, 1271.06m, 25.94m);
        await app.DispatchAsync();
        Assert.Equal((0m, 1390.06m), (await app.BalanceOfAsync(admin, "10000"), await app.BalanceOfAsync(admin, "1200")));

        // the discount takes its share of each rate back, tax included
        var discount = (await app.OfAsync(admin, invoice.Id)).Single(e => e.Lines.Any(l => l.Debit == 1271.06m));
        var lines = Lines(discount).ToDictionary(l => l.Account, l => l.Amount);
        Assert.Equal(25.94m, lines["8736"] + lines["8731"] + lines["1776"] + lines["1771"]);
        Assert.Equal((20m, 2m, 3.80m, 0.14m), (lines["8736"], lines["8731"], lines["1776"], lines["1771"]));

        await app.PayAsync(admin, p => p.ReverseAsync(rest.Id, new ReverseInput("R\u00fcckgabe")));
        await app.DispatchAsync();
        Assert.Equal(1297m, await app.BalanceOfAsync(admin, "10000"));
        Assert.Equal(119m, await app.BalanceOfAsync(admin, "1200"));
        Assert.Equal(216m, (await app.ReportsAsync(admin, r => r.VatAsync(NewYear, Today))).Payable);
        Assert.Equal(6, (await app.EntriesAsync(admin)).Count);
        Assert.Empty(await app.OpenAsync(admin));
    }

    [DatabaseFact]
    public async Task What_is_paid_too_much_stays_with_the_customer_until_it_is_given_back_or_offset()
    {
        var admin = await app.BooksAsync();
        var contact = await app.CustomerAsync(admin);
        var payment = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 300m, Method = "transfer", ContactId = contact }));
        await app.DispatchAsync();
        Assert.Equal(-300m, await app.BalanceOfAsync(admin, "10000"));

        var invoice = await app.SellAsync(admin, 100m, contact: contact);
        await app.DispatchAsync();
        await app.PayAsync(admin, async p =>
        {
            var item = (await app.AsAsync(admin, sp => ((MatBiz.Payments.Business.OpenItemService)sp.GetService(typeof(MatBiz.Payments.Business.OpenItemService))!).ForDocumentAsync(invoice.Id)))!.Item;
            return await p.AllocateAsync(payment.Id, new AllocateInput([new AllocationInput(item.Id, 119m, 0m)]));
        });
        await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { PaymentId = payment.Id, Amount = 181m, Method = "transfer" }));
        await app.DispatchAsync();
        Assert.Equal(0m, await app.BalanceOfAsync(admin, "10000"));
        Assert.Equal(119m, await app.BalanceOfAsync(admin, "1200"));
        Assert.Empty(await app.OpenAsync(admin));
    }

    [DatabaseFact]
    public async Task A_dunning_fee_is_no_sale_and_a_final_invoice_books_what_it_still_asks_for()
    {
        var admin = await app.BooksAsync();
        await app.DatevAsync(admin, "Fee~~~~", "2650");
        var contact = await app.CustomerAsync(admin);
        var invoice = await app.SellAsync(admin, null, contact, null, Line("Schlussrechnung", 1m, 1000m), Line("Abschlag", 1m, -400m));
        var paid = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 5m, Method = "transfer", ContactId = contact }));
        await app.PayAsync(admin, p => p.BookFeeAsync(paid.Id, new FeeInput(5m)));
        await app.DispatchAsync();
        Assert.Equal([("10000", 714m), ("1776", -114m), ("8400", -600m)], Lines(Assert.Single(await app.OfAsync(admin, invoice.Id))));
        Assert.Equal(-5m, await app.BalanceOfAsync(admin, "2650"));
        Assert.Equal(714m, await app.BalanceOfAsync(admin, "10000"));
        Assert.Equal(114m, (await app.ReportsAsync(admin, r => r.VatAsync(NewYear, Today))).Payable);
    }

    [DatabaseFact]
    public async Task Sales_without_tax_go_to_accounts_of_their_own_and_the_day_of_the_tax_is_the_one_of_the_return()
    {
        var admin = await app.BooksAsync();
        var french = await app.FrenchAsync(admin);
        var supply = await app.SellAsync(admin, 500m, InMay(5), french, Case(TaxCaseKeys.IntraEuSupply));
        var service = await app.SellAsync(admin, 200m, InMay(6), french, Case(TaxCaseKeys.EuService));
        var domestic = await app.CustomerAsync(admin, c => c with { VatId = "DE129273398" });
        var reverse = await app.SellAsync(admin, 300m, InMay(7), domestic, Case(TaxCaseKeys.ReverseCharge));
        var exempt = await app.SellAsync(admin, 80m, InMay(8), null, Case(TaxCaseKeys.Exempt, "Steuerfrei nach \u00a7 4 Nr. 21 UStG"));

        // supplied in April, billed in June: the tax counts in April
        var late = await app.SellAsync(admin, 100m, Today, null, d => d with { SupplyDate = new DateOnly(2026, 4, 20) });
        await app.DispatchAsync();
        foreach (var (document, account, amount) in new[] { (supply, "8125", 500m), (service, "8336", 200m), (reverse, "8337", 300m), (exempt, "8100", 80m) })
        {
            Assert.Equal([("10000", amount), (account, -amount)], Lines(Assert.Single(await app.OfAsync(admin, document.Id))));
        }

        var entry = Assert.Single(await app.OfAsync(admin, late.Id));
        Assert.Equal((Today, new DateOnly(2026, 4, 20)), (entry.EntryDate, entry.TaxDay));
        Assert.Equal(19m, (await app.ReportsAsync(admin, r => r.VatAsync(new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30)))).SaleTax);
        Assert.Equal(0m, (await app.ReportsAsync(admin, r => r.VatAsync(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30)))).SaleTax);
    }

    // ------------------------------------------------------------------------------------------------------------- suppliers

    [DatabaseFact]
    public async Task A_supplier_invoice_is_booked_when_it_is_approved_and_its_payment_when_it_is_paid()
    {
        var admin = await app.BooksAsync();
        await app.VendorsAsync(admin);
        var invoice = await app.BuyAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5) });
        await app.DispatchAsync();
        var booked = Assert.Single(await app.OfAsync(admin, invoice.Id));
        Assert.Equal([("1576", 38m), ("4900", 200m), ("70000", -238m)], Lines(booked));
        Assert.Contains("A-1", booked.Text, StringComparison.Ordinal);

        var payment = await app.PayablesAsync(admin, p => p.PayAsync(invoice.Id, new SupplierPaymentInput { Amount = 100m, Method = "transfer", Date = Today }));
        await app.DispatchAsync();
        Assert.Equal((-138m, -100m), (await app.BalanceOfAsync(admin, "70000"), await app.BalanceOfAsync(admin, "1200")));
        await app.PayablesAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Falsches Konto")));
        await app.DispatchAsync();
        Assert.Equal((-238m, 0m), (await app.BalanceOfAsync(admin, "70000"), await app.BalanceOfAsync(admin, "1200")));

        var again = (await app.EnvelopesAsync(admin, "kernel")).Where(e => e.Type is PurchasingEvents.PaymentRecorded or PurchasingEvents.PaymentReversed or PurchasingEvents.InvoiceApproved).ToList();
        Assert.Equal([PurchasingEvents.InvoiceApproved, PurchasingEvents.PaymentRecorded, PurchasingEvents.PaymentReversed], again.Select(e => e.Type).Distinct().Order(StringComparer.Ordinal));
        await Task.WhenAll(again.Select(e => app.TellAsync(admin, e)));
        Assert.Equal(3, (await app.EntriesAsync(admin)).Count);
        var vat = await app.ReportsAsync(admin, r => r.VatAsync(InMay(1), Today));
        Assert.Equal((0m, 38m, -38m), (vat.SaleTax, vat.InputTax, vat.Payable));
    }

    [DatabaseFact]
    public async Task Goods_from_the_eu_owe_their_tax_and_take_it_off_and_a_credit_note_turns_the_sides()
    {
        var admin = await app.BooksAsync();
        await app.VendorsAsync(admin);
        var french = await app.BuyAsync(admin, new SupplierPaper
        {
            Number = "F-1", Date = InMay(6), Supply = InMay(5), Seller = "Son et Lumiere", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new PaperLine("Lautsprecher", 1m, 1000m, Percent: 0m, Category: "K")],
        });
        await app.DispatchAsync();
        var open = await app.OpenAsync(admin);
        Assert.True(open.Count == 0, string.Join(" ", open.Select(o => o.Code + " " + o.Key)));
        Assert.Equal([("1574", 190m), ("1774", -190m), ("3425", 1000m), ("70000", -1000m)], Lines(Assert.Single(await app.OfAsync(admin, french.Id))));

        var invoice = await app.BuyAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(7), Supply = InMay(7) });
        var credit = await app.BuyAsync(admin, new SupplierPaper { Number = "G-1", TypeCode = "381", Preceding = "A-1", Date = InMay(8), Supply = InMay(8), Lines = [new PaperLine("Lautsprecher", 1m, 100m)] });
        await app.DispatchAsync();
        Assert.Equal([("1576", -19m), ("4900", -100m), ("70000", 119m)], Lines(Assert.Single(await app.OfAsync(admin, credit.Id))));
        Assert.Equal(-1000m - 238m + 119m, await app.BalanceOfAsync(admin, "70000"));
        var vat = await app.ReportsAsync(admin, r => r.VatAsync(InMay(1), Today));
        Assert.Equal((190m, 190m + 38m - 19m), (vat.SaleTax, vat.InputTax));
        Assert.NotEqual(invoice.Id, credit.Id);
    }

    [DatabaseFact]
    public async Task A_small_business_books_the_tax_of_its_suppliers_as_cost_and_owes_none()
    {
        var admin = await app.BooksAsync();
        await app.MasterAsync(admin, m => m with { SmallBusiness = true });
        await app.VendorsAsync(admin);
        var sold = await app.SellAsync(admin, 100m);
        var bought = await app.BuyAsync(admin, new SupplierPaper { Number = "A-1", Date = Today, Supply = Today });
        await app.DispatchAsync();
        Assert.Equal([("10000", 100m), ("8192", -100m)], Lines(Assert.Single(await app.OfAsync(admin, sold.Id))));
        Assert.Equal([("4900", 238m), ("70000", -238m)], Lines(Assert.Single(await app.OfAsync(admin, bought.Id))));
        var vat = await app.ReportsAsync(admin, r => r.VatAsync(NewYear, Today));
        Assert.Equal((0m, 0m), (vat.SaleTax, vat.InputTax));
    }

    [DatabaseFact]
    public async Task The_list_finds_by_text_number_and_source_and_an_entry_names_its_document()
    {
        var admin = await app.BooksAsync();
        var invoice = await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        await app.JournalAsync(admin, j => j.PostAsync(Rent(800m, InMay(3), "Miete Mai")));
        async Task<List<string>> AskAsync(ListRequest request) => [.. (await app.JournalAsync(admin, j => j.ListAsync(request))).Items.Select(e => e.Number)];
        Assert.Equal(["000001", "000002"], await AskAsync(new ListRequest())); // the newest day first, whenever it was booked
        Assert.All(app.Services.GetRequiredService<IEventTopology>().Events.Where(e => e.Type.StartsWith("accounting.", StringComparison.Ordinal)), e => Assert.Equal(AccountingRights.Read, e.Right));
        Assert.Equal(["000002", "000001"], await AskAsync(new ListRequest { Sort = "number", Descending = true }));
        Assert.Equal(["000002"], await AskAsync(new ListRequest { Search = "miete" }));
        Assert.Equal(["000001"], await AskAsync(new ListRequest { Search = invoice.Number }));
        Assert.Equal(["000002"], await AskAsync(new ListRequest { Filters = new Dictionary<string, string> { ["source"] = "Manual" } }));
        Assert.Equal(["000002"], await AskAsync(new ListRequest { Filters = new Dictionary<string, string> { ["period"] = "lastMonth" } }));
    }
}
