using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Accounting.AccountingFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Accounting;

/// <summary>What was there before the books, while they were off, or whose event was lost (E-11): booked exactly once.</summary>
[Collection(AccountingCollection.Name)]
public sealed class AccountingCatchUpTests(AccountingFactory app)
{
    [DatabaseFact]
    public async Task Setting_up_books_older_records_from_the_first_day_on_exactly_once()
    {
        var admin = await app.SwitchedOnAsync();
        await app.VendorsAsync(admin);
        var before = await app.SellAsync(admin, 1000m, new DateOnly(2026, 3, 31));
        var first = await app.SellAsync(admin, 100m, new DateOnly(2026, 4, 1));
        await app.PayAsync(admin, first.Id, 119m, day: InMay(4));
        var bought = await app.BuyAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5) });
        await app.PayablesAsync(admin, p => p.PayAsync(bought.Id, new SupplierPaymentInput { Amount = 238m, Method = "transfer", Date = InMay(20) }));
        await app.SetUpAsync(admin, from: new DateOnly(2026, 4, 1));
        await app.UnpostedAsync(admin, u => u.RetryAllAsync());

        // the events come after the books were set up: they find everything booked
        await app.DispatchAsync();
        await app.SweepAsync(admin);
        var entries = await app.EntriesAsync(admin);
        Assert.Equal(4, entries.Count);
        Assert.DoesNotContain(entries, e => e.ReferenceId == before.Id);
        Assert.Equal((0m, 0m, -119m), (await app.BalanceOfAsync(admin, "10000"), await app.BalanceOfAsync(admin, "70000"), await app.BalanceOfAsync(admin, "1200")));

        // an earlier start brings what is older, and nothing else again
        var books = await app.BooksOfAsync(admin);
        await app.AsAsync(admin, sp => ((MatBiz.Accounting.Business.BooksService)sp.GetService(typeof(MatBiz.Accounting.Business.BooksService))!).SaveAsync(
            new BooksInput { Chart = books.Chart, BookFrom = NewYear, AutoPost = true, Revision = books.Revision }));
        Assert.Equal(5, (await app.EntriesAsync(admin)).Count);
        Assert.Equal(1190m, await app.BalanceOfAsync(admin, "10000"));
        books = await app.BooksOfAsync(admin);
        Assert.Equal("book_from_later", await CodeAsync(() => app.SetUpAsync(admin, from: Today)));
        Assert.Equal(NewYear, books.BookFrom);
    }

    [DatabaseFact]
    public async Task An_event_that_was_lost_is_made_up_by_the_daily_run()
    {
        var admin = await app.BooksAsync();
        var invoice = await app.SellAsync(admin, 100m);

        // the worker stopped after it had taken the events, and before it booked
        foreach (var schema in new[] { "kernel", "invoicing", "payments" })
        {
            await app.ExecuteAsync(admin, $"UPDATE {schema}.\"OutboxMessage\" SET \"ProcessedDate\" = now() WHERE \"CompanyId\" = {admin.CompanyId} AND \"ProcessedDate\" IS NULL");
        }

        await app.DispatchAsync();
        Assert.Empty(await app.EntriesAsync(admin));
        await Task.WhenAll(app.SweepAsync(admin), app.SweepAsync(admin));
        Assert.Equal(invoice.Id, Assert.Single(await app.EntriesAsync(admin)).ReferenceId);
    }

    [DatabaseFact]
    public async Task Without_automatic_booking_nothing_is_booked_until_it_is_switched_on()
    {
        var admin = await app.BooksAsync(auto: false);
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        await app.SweepAsync(admin);
        Assert.Empty(await app.EntriesAsync(admin));
        Assert.Empty(await app.OpenAsync(admin));
        await app.SetUpAsync(admin);
        Assert.Single(await app.EntriesAsync(admin));
    }

    [DatabaseFact]
    public async Task A_payment_of_a_module_that_was_off_and_an_invoice_before_the_start_are_told_apart()
    {
        var admin = await app.BooksAsync(from: new DateOnly(2026, 5, 1));

        // the invoice is from before the books, its payment from after: the opening balance has the one, the journal the other
        var old = await app.SellAsync(admin, 100m, new DateOnly(2026, 4, 10));
        await app.PayAsync(admin, old.Id, 119m, day: InMay(10));
        await app.DispatchAsync();
        Assert.Equal([("10000", -119m), ("1200", 119m)], Lines(Assert.Single(await app.EntriesAsync(admin))));
        Assert.Empty(await app.OpenAsync(admin));
        await app.JournalAsync(admin, j => j.PostAsync(new PostingInput { EntryDate = InMay(1), Text = "Er\u00f6ffnung", Lines = [new PostingLineInput("10000", 119m), new PostingLineInput("9000", 0m, 119m)] }));
        Assert.Equal(0m, await app.BalanceOfAsync(admin, "10000"));
        Assert.Equal((0m, 0m), ((await app.ReportsAsync(admin, r => r.ResultAsync(NewYear, Today))).Result, (await app.ReportsAsync(admin, r => r.VatAsync(NewYear, Today))).Payable));
    }
}
