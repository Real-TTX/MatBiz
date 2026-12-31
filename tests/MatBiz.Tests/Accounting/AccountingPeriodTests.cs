using MatBiz.Accounting.Data;
using MatBiz.Accounting.Models;
using MatBiz.Contracts.Accounting;
using MatBiz.Domain.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Accounting.AccountingFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Accounting;

/// <summary>Closing months of the books (E-11) after their documents were locked (S-03): in order, once, for good.</summary>
[Collection(AccountingCollection.Name)]
public sealed class AccountingPeriodTests(AccountingFactory app)
{
    [DatabaseFact]
    public async Task A_closed_month_takes_no_entry_by_hand_and_an_automatic_one_goes_to_the_first_open_day()
    {
        var admin = await app.BooksAsync(from: new DateOnly(2026, 4, 1));
        await app.VendorsAsync(admin);
        await app.SellAsync(admin, 100m, new DateOnly(2026, 4, 10));
        await app.DispatchAsync();
        await app.JournalAsync(admin, j => j.PostAsync(Rent(800m, new DateOnly(2026, 4, 3))));
        await app.LockAsync(admin, 5);
        await CloseAsync(admin, 4);
        await CloseAsync(admin, 5);
        Assert.Equal(InMay(31), (await app.BooksOfAsync(admin)).ClosedUntil);

        Assert.Equal("books_closed", await CodeAsync(() => app.JournalAsync(admin, j => j.PostAsync(Rent(1m, InMay(31))))));
        await app.JournalAsync(admin, j => j.PostAsync(Rent(1m, new DateOnly(2026, 6, 1))));

        // a supplier invoice of May that comes now: its entry is in June and says so, its tax stays in May
        var late = await app.BuyAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5) });
        await app.DispatchAsync();
        var entry = Assert.Single(await app.OfAsync(admin, late.Id));
        Assert.Equal(new DateOnly(2026, 6, 1), entry.EntryDate);
        Assert.Contains("06.05.2026", entry.Text, StringComparison.Ordinal);

        // what is undone later is undone on an open day
        var april = (await app.EntriesAsync(admin)).Single(e => e.Text == "Miete" && e.Total == 800m);
        Assert.Equal(new DateOnly(2026, 6, 1), (await app.JournalAsync(admin, j => j.ReverseAsync(april.Id))).EntryDate);
    }

    [DatabaseFact]
    public async Task Months_are_closed_one_after_the_other_once_their_documents_are_locked()
    {
        var admin = await app.BooksAsync(from: new DateOnly(2026, 4, 1));
        await app.SellAsync(admin, 100m, new DateOnly(2026, 4, 10));
        await app.DispatchAsync();
        Assert.Equal("period_not_locked", await CodeAsync(() => CloseAsync(admin, 4)));
        await app.LockAsync(admin, 5);
        Assert.Equal("period_order", await CodeAsync(() => CloseAsync(admin, 5)));
        Assert.Equal("period_running", await CodeAsync(() => CloseAsync(admin, 6)));
        Assert.Equal("not_found", await CodeAsync(() => CloseAsync(admin, 3)));
        Assert.Equal(
            [(4, BooksPeriodState.Ready), (5, BooksPeriodState.Waiting), (6, BooksPeriodState.Running)],
            (await app.PeriodsAsync(admin, p => p.ListAsync(2026))).Where(p => p.Month is >= 4 and <= 6).Select(p => (p.Month, p.State)));

        // two people at once close it once
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => CodeAsync(() => CloseAsync(admin, 4))));
        Assert.Equal(1, await app.CountAsync(admin, "accounting.\"Period\""));
        Assert.Single(await app.EnvelopesAsync(admin, "accounting", AccountingEvents.PeriodClosed));
        Assert.Equal(BooksPeriodState.Closed, (await app.PeriodsAsync(admin, p => p.ListAsync(2026))).Single(p => p.Month == 4).State);
    }

    [DatabaseFact]
    public async Task A_month_with_something_that_is_not_booked_stays_open()
    {
        var admin = await app.BooksAsync(from: InMay(1));
        await app.DatevAsync(admin, "Revenue~taxable~19~~", null);
        await app.SellAsync(admin, 100m, InMay(10));

        // the event is still on its way: closing looks for itself
        await app.LockAsync(admin, 5);
        Assert.Equal("unposted_open", await CodeAsync(() => CloseAsync(admin, 5)));
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal(BooksPeriodState.Unposted, (await app.PeriodsAsync(admin, p => p.ListAsync(2026))).Single(p => p.Month == 5).State);
        await app.UnpostedAsync(admin, u => u.DismissAsync(item.Id, new DismissInput("Test", item.Revision)));
        Assert.Equal(BooksPeriodState.Closed, (await CloseAsync(admin, 5)).State);
    }

    [DatabaseFact]
    public async Task An_entry_and_the_closing_of_its_month_at_the_same_time_never_leave_an_entry_in_a_closed_month_after_it()
    {
        var admin = await app.BooksAsync(from: InMay(1));
        await app.SellAsync(admin, 100m, InMay(10));
        await app.DispatchAsync();
        await app.LockAsync(admin, 5);
        var tries = Enumerable.Range(1, 8).Select(n => CodeAsync(() => app.JournalAsync(admin, j => j.PostAsync(Rent(n, InMay(20)))))).ToList();
        var close = CodeAsync(() => CloseAsync(admin, 5));
        var codes = await Task.WhenAll(tries);
        Assert.Null(await close);
        Assert.All(codes, c => Assert.True(c is null or "books_closed", c));
        var entries = await app.EntriesAsync(admin);
        Assert.Equal(1 + codes.Count(c => c is null), entries.Count);

        // what the event of the closing says is what the month has
        Assert.Equal(entries.Count, (await app.PeriodsAsync(admin, p => p.ListAsync(2026))).Single(p => p.Month == 5).Entries);
        Assert.Equal("books_closed", await CodeAsync(() => app.JournalAsync(admin, j => j.PostAsync(Rent(9m, InMay(20))))));
    }

    [DatabaseFact]
    public async Task A_month_whose_documents_are_locked_still_takes_entries_by_hand_until_its_books_are_closed()
    {
        var admin = await app.BooksAsync(from: InMay(1));
        await app.SellAsync(admin, 100m, InMay(10));
        await app.DispatchAsync();
        await app.LockAsync(admin, 5);
        await app.JournalAsync(admin, j => j.PostAsync(Rent(800m, InMay(31), "Abschreibung", "4830", "0800")));
        await CloseAsync(admin, 5);
        Assert.Equal("books_closed", await CodeAsync(() => app.JournalAsync(admin, j => j.PostAsync(Rent(800m, InMay(31))))));

        // nor does the start of the books move before a closed month
        Assert.Equal("books_closed", await CodeAsync(() => app.SetUpAsync(admin, from: NewYear)));
    }

    [DatabaseFact]
    public async Task Books_kept_by_hand_close_no_month_before_somebody_looked_at_its_records()
    {
        var admin = await app.BooksAsync(from: InMay(1), auto: false);
        var first = await app.SellAsync(admin, 100m, InMay(10));
        var second = await app.SellAsync(admin, 200m, InMay(11));
        var third = await app.SellAsync(admin, 300m, InMay(12));
        await app.SellAsync(admin, 400m);
        await app.DispatchAsync();
        await app.LockAsync(admin, 5);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal("unposted_open", await CodeAsync(() => CloseAsync(admin, 5)));
        }

        // the three of May, June goes on
        var open = (await app.OpenAsync(admin)).ToDictionary(o => o.ReferenceId!.Value);
        Assert.Equal(new[] { first.Id, second.Id, third.Id }.Order(), open.Keys.Order());
        Assert.All(open.Values, o => Assert.Equal((LedgerGapCode.AutoPostOff, true), (o.Code, o.CanRetry)));
        Assert.Equal(BooksPeriodState.Unposted, (await app.PeriodsAsync(admin, p => p.ListAsync(2026))).Single(p => p.Month == 5).State);

        // the three ways out: by MatBiz, by hand, with a word
        Assert.Equal(new RetryResultDto(1, 0), await app.UnpostedAsync(admin, u => u.RetryAsync(open[first.Id].Id)));
        await app.JournalAsync(admin, j => j.PostAsync(Rent(238m, InMay(11), debit: "10000", credit: "8400") with { UnpostedId = open[second.Id].Id }));
        await app.UnpostedAsync(admin, u => u.DismissAsync(open[third.Id].Id, new DismissInput("Schon von Hand gebucht", open[third.Id].Revision)));
        Assert.Equal(BooksPeriodState.Closed, (await CloseAsync(admin, 5)).State);

        // switched on later, only what is new is booked
        await app.SetUpAsync(admin, from: InMay(1));
        Assert.Equal([119m, 238m, 476m], (await app.EntriesAsync(admin)).Select(e => e.Total));
        Assert.Empty(await app.OpenAsync(admin));
    }

    [DatabaseFact]
    public async Task Trying_all_books_nothing_twice_that_was_booked_by_hand()
    {
        var admin = await app.BooksAsync(from: InMay(1), auto: false);
        await app.SellAsync(admin, 100m, InMay(10));
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/accounting/Unposted");
        Assert.DoesNotContain("Alles gebucht", page, StringComparison.Ordinal);
        Assert.Contains("Nichts offen", page, StringComparison.Ordinal);

        // by hand, without a word that it is this invoice
        await app.JournalAsync(admin, j => j.PostAsync(Rent(119m, InMay(10), "Rechnung", debit: "1200", credit: "8400")));
        await app.LockAsync(admin, 5);
        Assert.Equal("unposted_open", await CodeAsync(() => CloseAsync(admin, 5)));
        Assert.DoesNotContain("data-retry-all", await client.AssertPageAsync("/accounting/Unposted"), StringComparison.Ordinal);
        Assert.Equal(new RetryResultDto(0, 1), await app.UnpostedAsync(admin, u => u.RetryAllAsync()));
        Assert.Equal((-119m, 0m), (await app.BalanceOfAsync(admin, "8400"), await app.BalanceOfAsync(admin, "10000")));

        // one alone is a decision
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal((LedgerGapCode.AutoPostOff, true, "Zu diesem Vorgang geh\u00f6rt noch keine Buchung."), (item.Code, item.CanRetry, item.Reason));
        Assert.Equal(new RetryResultDto(1, 0), await app.UnpostedAsync(admin, u => u.RetryAsync(item.Id)));
    }

    [DatabaseFact]
    public async Task Automatic_booking_switched_while_a_month_is_closing_closes_nothing()
    {
        var admin = await app.BooksAsync(from: InMay(1), auto: false);
        await app.SellAsync(admin, 100m, InMay(10));
        await app.DispatchAsync();
        await app.LockAsync(admin, 5);
        Assert.Equal("unposted_open", await CodeAsync(() => CloseAsync(admin, 5)));
        var item = Assert.Single(await app.OpenAsync(admin));
        await app.UnpostedAsync(admin, u => u.DismissAsync(item.Id, new DismissInput("Schon gebucht", item.Revision)));
        var code = await app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<AccountingDbContext>();
            await using var held = await db.Database.BeginTransactionAsync();
            await db.LockAllAsync<JournalEntry>();

            // it has looked for what is missing and waits for the journal
            var closing = CodeAsync(() => CloseAsync(admin, 5));
            await Task.Delay(TimeSpan.FromSeconds(2));
            await db.Books.ExecuteUpdateAsync(b => b.SetProperty(x => x.AutoPost, true));
            await held.CommitAsync();
            return await closing;
        });
        Assert.Equal("conflict", code);
        Assert.Equal(0, await app.CountAsync(admin, "accounting.\"Period\""));
        Assert.Equal(BooksPeriodState.Closed, (await CloseAsync(admin, 5)).State);
    }

    [DatabaseFact]
    public async Task The_first_day_of_the_books_moved_while_a_month_is_closing_counts()
    {
        var admin = await app.BooksAsync(from: InMay(1));
        await app.SellAsync(admin, 100m, InMay(10));
        await app.DispatchAsync();
        await app.LockAsync(admin, 5);
        var code = await app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<AccountingDbContext>();
            await using var held = await db.Database.BeginTransactionAsync();
            await db.LockAllAsync<JournalEntry>();

            // it has read the first day and waits for the journal
            var closing = CodeAsync(() => CloseAsync(admin, 5));
            await Task.Delay(TimeSpan.FromSeconds(2));
            await db.Books.ExecuteUpdateAsync(b => b.SetProperty(x => x.BookFrom, NewYear));
            await held.CommitAsync();
            return await closing;
        });
        Assert.Equal("period_order", code);
        Assert.Equal(0, await app.CountAsync(admin, "accounting.\"Period\""));
    }

    private Task<PeriodDto> CloseAsync(BizActor actor, int month) => app.PeriodsAsync(actor, p => p.CloseAsync(2026, month));
}
