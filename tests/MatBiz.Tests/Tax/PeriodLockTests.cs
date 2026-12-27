using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Tax.Data;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using MatBiz.Tests.Used;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>Closing months (S-03): in order, only without a finding, for good; and what a closed month still takes.</summary>
[Collection(TaxCollection.Name)]
public sealed class PeriodLockTests(TaxFactory app)
{
    private async Task<(long Company, BizActor Admin, Guid Contact)> StartAsync()
    {
        var company = await app.CompanyAsync("Festschreiben");
        var admin = TestActors.Admin(company);
        return (company, admin, await app.CustomerAsync(admin));
    }

    [DatabaseFact]
    public async Task A_locked_month_refuses_issuing_with_a_date_inside_and_a_counter_document_goes_to_the_open_month()
    {
        var (_, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var draft = await app.DraftOnAsync(admin, contact, InMay(5), 50m);
        var closed = await app.LockAsync(admin, PeriodKit.May);
        Assert.Equal((1, 100m, 19m, 119m), (closed.Documents, closed.Net, closed.Tax, closed.Gross));

        // the draft says so before anybody tries, and the issue is refused
        var seen = await app.GetAsync(admin, draft.Id);
        Assert.Contains(seen.Problems, p => p.Code == PeriodGuard.Locked && p.Blocking);
        var refused = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(admin, seen));
        Assert.Contains(refused.Problems, p => p.Code == PeriodGuard.Locked);
        Assert.Null((await app.GetAsync(admin, draft.Id)).Number);

        // what was wrong in May is put right in June
        await app.CancelAsync(admin, invoice.Id);
        var counter = Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));
        Assert.Equal((Today, DocumentPhase.Issued), (counter.DocumentDate, counter.Phase));
        Assert.True((await app.LocksAsync(admin, l => l.VerifyAsync())).Passed);

        // a payment of the month is refused too, one of today is not
        var open = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 2), 100m);
        Assert.Equal("period_locked", await InvoicingFactory.CodeAsync(() => app.PayAsync(admin, open.Id, 119m, 0m, InMay(31))));
        await app.PayAsync(admin, open.Id, 119m, 0m, Today);
    }

    [DatabaseFact]
    public async Task A_paper_of_a_supplier_counts_on_the_day_it_came_in()
    {
        var (company, admin, contact) = await StartAsync();
        await app.VendorsAsync(admin);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.LockAsync(admin, PeriodKit.May);

        // written in May, in the house today: it goes into June
        var late = await app.ApprovedAsync(admin, new SupplierPaper { Number = "S-1", Date = InMay(20), Supply = InMay(20) });
        Assert.Equal(DocumentPhase.Issued, late.Phase);
        Assert.True((await app.LocksAsync(admin, l => l.VerifyAsync())).Passed);
        Assert.True(company > 0);
    }

    [DatabaseFact]
    public async Task A_booking_of_the_stock_by_hand_is_refused_in_a_locked_month()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.LockAsync(admin, PeriodKit.May);
        var item = await app.AsAsync(admin, async sp => (await sp.GetRequiredService<MatBiz.Items.Business.ItemService>().CreateAsync(new Contracts.Items.ItemInput { Name = "Verst\u00e4rker", SalesPrice = 10m, TracksStock = true })).Id);
        Task BookAsync(DateOnly day) => app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Stock.Business.StockService>().BookAsync(new Contracts.Stock.BookingInput { ItemId = item, Quantity = 1m, MovementDate = day }));
        var refused = await Assert.ThrowsAsync<Contracts.BizException>(() => BookAsync(InMay(31)));
        Assert.Equal(("period_locked", "MovementDate"), (refused.Code, refused.Field));
        await BookAsync(new DateOnly(2026, 6, 1));

        // what happened elsewhere and waited for the stock (a sale of the till) is booked today instead of never
        var till = await app.AsAsync(admin, sp => sp.GetRequiredService<Contracts.Stock.IStockBooking>().BookAsync(
            new Contracts.Stock.StockSource("pos.receipt", Guid.CreateVersion7(), "K-1") { Date = InMay(30) }, "out", [new Contracts.Stock.StockBookingLine(item, -1m)]));
        var movement = await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Stock.Data.StockDbContext>().StockMovement.SingleAsync(m => m.AppId == till.MovementIds[0]));
        Assert.Equal((true, Today), (till.Booked, movement.MovementDate));
    }

    [DatabaseFact]
    public async Task A_voucher_of_a_purchase_from_a_person_can_be_taken_back_after_its_month_was_closed()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var piece = await app.SinglePieceAsync(admin, "Thorens TD 160", 449m);
        var voucher = await app.BuyAsync(admin, piece, 249m, InMay(12));

        // another piece is bought and sold in May: that margin is what May says
        var sold = await app.SinglePieceAsync(admin, "Dual 1019", 199m);
        var bought = await app.BuyAsync(admin, sold, 99m, InMay(12));
        var sale = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [sold], d => d with { DocumentDate = InMay(20), SupplyDate = InMay(20) });
        await app.IssueAsync(admin, sale);
        await PaymentsFactoryDispatchAsync();
        var closed = await app.LockAsync(admin, PeriodKit.May);
        var before = await StateAsync();

        var cancelled = await app.ActAsync(admin, voucher, "cancel", "Verk\u00e4ufer ist zur\u00fcckgetreten");
        await PaymentsFactoryDispatchAsync();
        Assert.Equal((DocumentPhase.Cancelled, InMay(12), voucher.Number), (cancelled.Phase, cancelled.DocumentDate, cancelled.Number));

        // person, day and reason are in the log; the digest, the margins, the tax and what goes to DATEV are what they were
        var entry = await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking()
            .Where(a => a.CompanyId == company && a.RecordId == voucher.Id).OrderByDescending(a => a.Id).ToListAsync());
        Assert.Contains(entry, a => a.ActorId == TestActors.AdminId && DateOnly.FromDateTime(a.OccurredDate) == Today && ((a.Summary ?? string.Empty) + a.Changes).Contains("zur\u00fcckgetreten", StringComparison.Ordinal));
        Assert.True(await app.LocksAsync(admin, l => l.VerifyAsync()) is { Passed: true, FilesPassed: true });
        Assert.Equal(before, await StateAsync());
        Assert.Equal(3, closed.Documents);

        // of a piece that is sold the purchase stays: its margin stands on it
        Assert.Equal("used_piece_sold", await InvoicingFactory.CodeAsync(() => app.ActAsync(admin, bought, "cancel", "Falsch")));

        async Task<string> StateAsync()
        {
            var parts = new List<object>();
            foreach (var month in new[] { TaxFactory.May, June })
            {
                parts.Add((await app.ReturnAsync(admin, month)).Fields.Where(f => f.Base != 0m || f.Tax != 0m).Select(f => $"{f.Key} {f.Base} {f.Tax}"));
                var range = new Contracts.Tax.DatevRange(month.First, month.Last);
                var preview = await app.AsAsync(admin, sp => sp.GetRequiredService<DatevExportService>().PreviewAsync(range));
                parts.Add(new { preview.Sources, preview.Bookings });
                var book = await app.MarginAsync(admin, m => m.TotalsAsync(new Contracts.Used.MarginQuery(month.First, month.Last)));
                parts.Add(new { book.Margin, book.MarginVat });
            }

            return System.Text.Json.JsonSerializer.Serialize(parts);
        }

        Task PaymentsFactoryDispatchAsync() => MatBiz.Tests.Payments.PaymentsFactory.DispatchAsync(app);
    }

    [DatabaseFact]
    public async Task Months_are_locked_in_order_and_there_is_no_way_back()
    {
        var (company, admin, contact) = await StartAsync();
        Assert.Null(await app.LocksAsync(admin, l => l.NextAsync()));
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 3, 4), 100m);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 200m);
        var next = await app.LocksAsync(admin, l => l.NextAsync());
        Assert.Equal((2026, 3, true, (IntegrityDto?)null), (next!.Year, next.Month, next.IsOver, next.Check));
        Assert.Equal("not_next", await InvoicingFactory.CodeAsync(() => app.LockAsync(admin, PeriodKit.May)));
        Assert.Equal("not_next", await InvoicingFactory.CodeAsync(() => app.LockAsync(admin, new PeriodLockInput(2026, 2))));

        var march = await app.LockAsync(admin, new PeriodLockInput(2026, 3));
        Assert.Equal(march, await app.LockAsync(admin, new PeriodLockInput(2026, 3)));
        var april = await app.LockAsync(admin, PeriodKit.April);
        Assert.Equal((0, march.Digest), (april.Documents, april.PreviousDigest));
        await app.LockAsync(admin, PeriodKit.May);
        Assert.Equal("period_not_over", await InvoicingFactory.CodeAsync(() => app.LockAsync(admin, new PeriodLockInput(2026, 6))));
        Assert.Equal([5, 4, 3], (await app.LocksAsync(admin, l => l.ListAsync(2026))).Select(l => l.Month));

        // neither changed nor deleted, whoever tries
        foreach (var change in new Action<TaxDbContext, MatBiz.Tax.Models.PeriodLock>[] { (_, l) => l.Gross = 1m, (db, l) => db.Remove(l) })
        {
            await Assert.ThrowsAnyAsync<Exception>(() => app.AsAsync(admin, async sp =>
            {
                var db = sp.GetRequiredService<TaxDbContext>();
                change(db, await db.PeriodLock.FirstAsync());
                await db.SaveChangesAsync();
            }));
        }

        // the event and the entry in the log
        var (events, entries) = await app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            return (await sp.GetRequiredService<TaxDbContext>().OutboxMessage.CountAsync(m => m.CompanyId == company && m.Type == TaxEvents.PeriodLocked),
                await db.Set<AuditLog>().CountAsync(a => a.CompanyId == company && a.Action == "locked" && a.RecordType == PeriodLockService.RecordType));
        });
        Assert.Equal((3, 3), (events, entries));
    }

    [DatabaseFact]
    public async Task A_lock_is_refused_while_a_number_is_missing_or_a_hash_is_broken()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var middle = await app.InvoiceOnAsync(admin, contact, InMay(5), 200m);
        await app.InvoiceOnAsync(admin, contact, InMay(6), 300m);

        await app.TamperAsync(company, (d, _) => d.Where(x => x.AppId == middle.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.GrossTotal, 1m)));
        Assert.Equal("check_open", await InvoicingFactory.CodeAsync(() => app.LockAsync(admin, PeriodKit.May)));
        var next = await app.LocksAsync(admin, l => l.NextAsync());
        Assert.Equal(1, next!.Check!.Points.Single(p => p.Code == IntegrityCodes.Hashes).Count);
        Assert.Empty(await app.LocksAsync(admin, l => l.ListAsync(2026)));

        await app.TamperAsync(company, async (d, db) =>
        {
            await db.Set<DocumentLine>().Where(l => d.Any(x => x.AppId == middle.Id && x.Id == l.DocumentId)).ExecuteDeleteAsync();
            await d.Where(x => x.AppId == middle.Id).ExecuteDeleteAsync();
        });
        Assert.Equal("check_open", await InvoicingFactory.CodeAsync(() => app.LockAsync(admin, PeriodKit.May)));
        var numbers = (await app.LocksAsync(admin, l => l.NextAsync()))!.Check!.Points.Single(p => p.Code == IntegrityCodes.Numbers);
        Assert.Equal((1, middle.Number), (numbers.Count, Assert.Single(numbers.Items).Text));
    }

    [DatabaseFact]
    public async Task The_chain_of_digests_names_the_first_month_that_was_tampered_with()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 3, 4), 100m);
        var april = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 4, 4), 200m);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 300m);
        foreach (var month in new[] { 3, 4, 5 })
        {
            await app.LockAsync(admin, new PeriodLockInput(2026, month));
        }

        Assert.Equal((true, 3, (int?)null), (await VerifyAsync()));

        // somebody changes the document and its stored hash with it: the digest of the month still knows
        await app.TamperAsync(company, (d, _) => d.Where(x => x.AppId == april.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DocumentDate, new DateOnly(2026, 4, 5)).SetProperty(x => x.ContentHash, new string('0', 64))));
        Assert.Equal((false, 3, (int?)4), await VerifyAsync());

        // and one that was taken out
        await app.TamperAsync(company, (d, _) => d.Where(x => x.AppId == april.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DocumentDate, new DateOnly(2026, 3, 5))));
        Assert.Equal((false, 3, (int?)3), await VerifyAsync());

        async Task<(bool, int, int?)> VerifyAsync()
        {
            var found = await app.LocksAsync(admin, l => l.VerifyAsync());
            return (found.Passed, found.Months, found.Month);
        }
    }

    [DatabaseFact]
    public async Task A_document_that_is_issued_while_the_month_is_closed_is_in_it_or_refused()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var draft = await app.DraftOnAsync(admin, contact, InMay(5), 50m);
        app.Probe.IssueDelay[company] = TimeSpan.FromSeconds(1);
        try
        {
            var issue = Task.Run(() => app.IssueAsync(admin, draft));
            await Task.Delay(300);
            var closed = await app.LockAsync(admin, PeriodKit.May);
            var issued = await Task.WhenAny(issue) is { IsCompletedSuccessfully: true };
            Assert.Equal(issued ? 2 : 1, closed.Documents);
        }
        finally
        {
            app.Probe.IssueDelay.TryRemove(company, out _);
        }

        Assert.True((await app.LocksAsync(admin, l => l.VerifyAsync())).Passed);
    }

    [DatabaseFact]
    public async Task Two_who_close_at_once_close_one_month()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var both = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => app.LockAsync(admin, PeriodKit.May))));
        Assert.Equal(both[0].Id, both[1].Id);
        Assert.Single(await app.LocksAsync(admin, l => l.ListAsync(2026)));
    }

    [DatabaseFact]
    public async Task With_the_module_off_nothing_is_locked()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.LockAsync(admin, PeriodKit.May);
        Assert.True(await LockedAsync());
        await app.WhileOffAsync(company, ModuleIds.Tax, async () =>
        {
            Assert.False(await LockedAsync());
            await app.InvoiceOnAsync(admin, contact, InMay(5), 100m);
        });

        // what came in meanwhile is told, not hidden
        Assert.True(await LockedAsync());
        var found = await app.LocksAsync(admin, l => l.VerifyAsync());
        Assert.Equal((false, 5, 1, 2), (found.Passed, found.Month, found.Documents, found.Found));

        Task<bool> LockedAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<IPeriodLocks>().IsLockedAsync(InMay(4)));
    }

    [DatabaseFact]
    public async Task A_month_that_waits_too_long_is_a_thing_to_do()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 4, 4), 100m);
        var closer = TestActors.Person(company, TaxModule.Read, TaxModule.Lock);
        Assert.Equal(PeriodLockTodoSource.KeyOf(new DateOnly(2026, 4, 1)), Assert.Single(await PointsAsync(closer)).Key);
        Assert.Empty(await PointsAsync(TestActors.Person(company, TaxModule.Read)));

        // May is over since two weeks: forty days are not
        await app.LockAsync(closer, PeriodKit.April);
        Assert.Empty(await PointsAsync(closer));

        async Task<List<TodoDto>> PointsAsync(BizActor actor)
        {
            await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
            return [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<TodoService>().ListAsync(new TodoQuery()))).Items.Where(t => t.Kind == PeriodLockTodoSource.Kind)];
        }
    }
}
