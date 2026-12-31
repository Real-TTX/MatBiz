using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Pos;
using MatBiz.Items.Business;
using MatBiz.Contracts.Items;
using MatBiz.Domain;
using MatBiz.Kernel.Hosting;
using MatBiz.Pos.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Accounting.AccountingFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Accounting;

/// <summary>A closed shift of a till in the books (E-10, E-11), and what the reader of the shifts hands out.</summary>
[Collection(AccountingCollection.Name)]
public sealed class AccountingTillTests(AccountingFactory app)
{
    [DatabaseFact]
    public async Task A_closed_shift_is_one_entry_and_cash_nobody_explained_waits()
    {
        var admin = await app.BooksAsync();
        await app.SwitchAsync(admin, ModuleIds.Pos, true);
        await app.DatevAsync(admin, "Money~~~~card", "1360");
        app.Sign(admin);
        var till = Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<RegisterService>().ListAsync()));
        var cable = await ItemAsync(admin, "Kabel", 11.90m, "standard");
        var book = await ItemAsync(admin, "Heft", 10.70m, "reduced");
        var shift = await ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(0m)));
        await SellAsync(admin, till, new PosTenderInput(TenderKind.Cash, 22.60m), cable, book);
        await SellAsync(admin, till, new PosTenderInput(TenderKind.Card, 11.90m), cable);

        // an open shift is nobody's business yet
        Assert.Empty(await ClosedAsync(admin));
        var report = await ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(20m)));
        await app.DispatchAsync();
        Assert.Equal([LedgerGapCode.TillCash], (await app.OpenAsync(admin)).Select(o => o.Code));
        var entry = Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal([("1000", 22.60m), ("1360", 11.90m), ("1771", -0.70m), ("1776", -3.80m), ("8300", -10m), ("8400", -20m)], Lines(entry));
        Assert.Equal((PosNames.Shift, shift.Id, Today), (entry.ReferenceType, entry.ReferenceId, entry.EntryDate));
        var cash = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal((LedgerGapCode.TillCash, -2.60m, false), (cash.Code, cash.Amount, cash.CanRetry));
        Assert.Equal(report.Shift.Id, Assert.Single(await ClosedAsync(admin)).Report.Shift.Id);

        // closed days are found again and booked once
        await app.SweepAsync(admin);
        Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal(4.50m, (await app.ReportsAsync(admin, r => r.VatAsync(NewYear, Today))).SaleTax);

        // another company reads no shift of this one, and with the till off there is none
        Assert.Empty(await ClosedAsync(await app.BooksAsync()));
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Pos, async () => Assert.Empty(await ClosedAsync(admin)));
    }

    [DatabaseFact]
    public async Task A_shift_over_the_end_of_a_month_has_each_sale_in_its_own_month()
    {
        var (admin, till, cable) = await TillAsync();
        await app.SellAsync(admin, 100m, InMay(10));
        var shift = await ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(0m)));

        // one minute before midnight and half an hour after it, both on the 31st in UTC
        await SoldAsync(admin, await SellAsync(admin, till, new PosTenderInput(TenderKind.Cash, 23.80m), cable, cable), "2026-05-31 21:59:00+00");
        await SoldAsync(admin, await SellAsync(admin, till, new PosTenderInput(TenderKind.Card, 11.90m), cable), "2026-05-31 22:30:00+00");
        await OpenedAsync(admin, shift, "2026-05-30 08:00:00+00");

        // while it is open, May is not over for the books
        await app.LockAsync(admin, 5);
        for (var month = 1; month <= 4; month++)
        {
            await app.PeriodsAsync(admin, p => p.CloseAsync(2026, month));
        }

        Assert.Equal("shift_open", await CodeAsync(() => app.PeriodsAsync(admin, p => p.CloseAsync(2026, 5))));
        await ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(30m)));
        await app.DispatchAsync();
        await Task.WhenAll(app.SweepAsync(admin), app.SweepAsync(admin));

        // the method without an account keeps only its own month waiting
        var parts = await app.OfAsync(admin, shift.Id);
        var may = Assert.Single(parts);
        Assert.Equal((InMay(31), InMay(31)), (may.EntryDate, may.TaxDay));
        Assert.Equal([("1000", 23.80m), ("1776", -3.80m), ("8400", -20m)], Lines(may));
        Assert.Contains("Mai 2026", may.Text, StringComparison.Ordinal);
        var open = await app.OpenAsync(admin);
        Assert.Equal([(LedgerGapCode.AccountMissing, 11.90m, Today), (LedgerGapCode.TillCash, 6.20m, Today)], open.Select(o => (o.Code, o.Amount, o.Date)).OrderBy(o => o.Code));
        await app.DatevAsync(admin, "Money~~~~card", "1360");
        Assert.Equal(1, (await app.UnpostedAsync(admin, u => u.RetryAllAsync())).Booked);
        parts = await app.OfAsync(admin, shift.Id);
        Assert.Equal([("1360", 11.90m), ("1776", -1.90m), ("8400", -10m)], Lines(parts[1]));
        Assert.Equal(Today, parts[1].EntryDate);
        Assert.Equal((22.80m, 1.90m), (await TaxAsync(admin, 5), await TaxAsync(admin, 6)));
        Assert.Equal(BooksPeriodState.Closed, (await app.PeriodsAsync(admin, p => p.CloseAsync(2026, 5))).State);
        await app.SweepAsync(admin);
        Assert.Equal(2, (await app.OfAsync(admin, shift.Id)).Count);
    }

    [DatabaseFact]
    public async Task A_shift_with_a_practice_receipt_waits_in_the_first_month_it_sold_in()
    {
        var (admin, till, cable) = await TillAsync();
        var shift = await ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(0m)));
        await SoldAsync(admin, await SellAsync(admin, till, new PosTenderInput(TenderKind.Cash, 11.90m), cable), "2026-05-30 10:00:00+00");
        await SellAsync(admin, till, new PosTenderInput(TenderKind.Cash, 11.90m), cable);
        await OpenedAsync(admin, shift, "2026-05-30 08:00:00+00");
        await ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(23.80m)));
        Assert.Equal(1, await app.ExecuteAsync(admin, $"UPDATE pos.\"Shift\" SET \"ClosingData\" = \"ClosingData\" || jsonb_build_object('isTraining', true) WHERE \"CompanyId\" = {admin.CompanyId} AND \"AppId\" = '{shift.Id}'"));
        await app.DispatchAsync();
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal((LedgerGapCode.Practice, InMay(30), 23.80m), (item.Code, item.Date, item.Amount));
    }

    [DatabaseFact]
    public async Task The_part_of_an_earlier_month_is_found_again_when_everything_is_tried_once_more()
    {
        var (admin, till, cable) = await TillAsync();
        var shift = await ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(0m)));
        await SoldAsync(admin, await SellAsync(admin, till, new PosTenderInput(TenderKind.Card, 11.90m), cable), "2026-05-30 10:00:00+00");
        await OpenedAsync(admin, shift, "2026-05-30 08:00:00+00");
        await ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(0m)));
        await app.DispatchAsync();

        // nothing was sold in the month of the closing: there is nothing to book and nothing to say
        var item = Assert.Single(await app.OpenAsync(admin));
        Assert.Equal((LedgerGapCode.AccountMissing, InMay(30)), (item.Code, item.Date));
        await app.DatevAsync(admin, "Money~~~~card", "1360");
        Assert.Equal(new RetryResultDto(1, 0), await app.UnpostedAsync(admin, u => u.RetryAllAsync()));
        Assert.Equal(InMay(30), Assert.Single(await app.EntriesAsync(admin)).TaxDay);
    }

    [DatabaseTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_shift_that_was_booked_whole_gets_no_further_parts_until_somebody_books_it_anew(bool byHand)
    {
        var (admin, till, cable) = await TillAsync();
        if (byHand)
        {
            await app.DatevAsync(admin, "Revenue~taxable~19~~", null);
        }

        var shift = await ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(0m)));
        var first = await SellAsync(admin, till, new PosTenderInput(TenderKind.Cash, 23.80m), cable, cable);
        await SellAsync(admin, till, new PosTenderInput(TenderKind.Cash, 11.90m), cable);
        await ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(35.70m)));
        await app.DispatchAsync();
        if (byHand)
        {
            var item = Assert.Single(await app.OpenAsync(admin));
            await app.JournalAsync(admin, j => j.PostAsync(Rent(35.70m, credit: "8400", debit: "1000") with { UnpostedId = item.Id }));
            await app.DatevAsync(admin, "Revenue~taxable~19~~", "8400");
        }

        // as if it had been booked before the months were told apart
        await SoldAsync(admin, first, "2026-05-31 10:00:00+00");
        await OpenedAsync(admin, shift, "2026-05-30 08:00:00+00");
        await app.SweepAsync(admin);
        await app.SweepAsync(admin);
        var whole = Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal(35.70m, whole.Total);
        Assert.Empty(await app.OpenAsync(admin));

        // undone, it waits as one: no month of it comes back by itself
        await app.JournalAsync(admin, j => j.ReverseAsync(whole.Id));
        if (byHand)
        {
            return;
        }

        await app.SweepAsync(admin);
        Assert.Equal(2, (await app.EntriesAsync(admin)).Count);
        await app.UnpostedAsync(admin, async u => await u.RetryAsync(Assert.Single(await app.OpenAsync(admin)).Id));
        await app.SweepAsync(admin);
        Assert.Equal([(Today, 35.70m), (Today, 35.70m), (Today, 11.90m), (InMay(31), 23.80m)], (await app.EntriesAsync(admin)).Select(e => (e.TaxDay, e.Total)));
        Assert.Empty(await app.OpenAsync(admin));
        Assert.Equal((3.80m, 1.90m), (await TaxAsync(admin, 5), await TaxAsync(admin, 6)));
    }

    /// <summary>Books and a till that signs, and something to sell.</summary>
    private async Task<(BizActor Admin, PosRegisterDto Till, ItemDto Cable)> TillAsync()
    {
        var admin = await app.BooksAsync();
        await app.SwitchAsync(admin, ModuleIds.Pos, true);
        app.Sign(admin);
        return (admin, Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<RegisterService>().ListAsync())), await ItemAsync(admin, "Kabel", 11.90m, "standard"));
    }

    private async Task<decimal> TaxAsync(BizActor actor, int month) =>
        (await app.ReportsAsync(actor, r => r.VatAsync(new DateOnly(2026, month, 1), new DateOnly(2026, month, 1).AddMonths(1).AddDays(-1)))).SaleTax;

    /// <summary>Moves a receipt to another moment: the clock of the tests is shared.</summary>
    private async Task SoldAsync(BizActor actor, PosSaleDto sale, string at) =>
        Assert.Equal(1, await app.ExecuteAsync(actor, $"UPDATE pos.\"Sale\" SET \"FinishedDate\" = '{at}' WHERE \"CompanyId\" = {actor.CompanyId} AND \"Number\" = '{sale.Number}'"));

    private async Task OpenedAsync(BizActor actor, PosShiftDto shift, string at) =>
        Assert.Equal(1, await app.ExecuteAsync(actor, $"UPDATE pos.\"Shift\" SET \"OpenedDate\" = '{at}' WHERE \"CompanyId\" = {actor.CompanyId} AND \"AppId\" = '{shift.Id}'"));

    private Task<IReadOnlyList<PosClosedShiftDto>> ClosedAsync(BizActor actor) => app.AsAsync(actor, sp =>
        sp.GetRequiredService<IShiftReader>().ClosedAsync(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)));

    private Task<T> ShiftsAsync<T>(BizActor actor, Func<ShiftService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<ShiftService>()));

    private Task<ItemDto> ItemAsync(BizActor actor, string name, decimal gross, string rate) => app.AsAsync(actor, sp =>
        sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name, SalesPrice = gross, PriceMode = PriceMode.Gross, RateClass = rate }));

    private Task<PosSaleDto> SellAsync(BizActor actor, PosRegisterDto till, PosTenderInput tender, params ItemDto[] items) => app.AsAsync(actor, sp => sp.GetRequiredService<SaleService>().CompleteAsync(
        new PosSaleInput { RegisterId = till.Id, Lines = [.. items.Select(i => new PosSaleLineInput { ItemId = i.Id, Quantity = 1m })], Payments = [tender] }, Guid.CreateVersion7().ToString("D")));
}
