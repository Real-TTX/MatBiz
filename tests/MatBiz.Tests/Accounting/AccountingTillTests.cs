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
        Assert.Equal(report.Shift.Id, Assert.Single(await ClosedAsync(admin)).Shift.Id);

        // closed days are found again and booked once
        await app.SweepAsync(admin);
        Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal(4.50m, (await app.ReportsAsync(admin, r => r.VatAsync(NewYear, Today))).SaleTax);

        // another company reads no shift of this one, and with the till off there is none
        Assert.Empty(await ClosedAsync(await app.BooksAsync()));
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Pos, async () => Assert.Empty(await ClosedAsync(admin)));
    }

    private Task<IReadOnlyList<PosShiftReportDto>> ClosedAsync(BizActor actor) => app.AsAsync(actor, sp =>
        sp.GetRequiredService<IShiftReader>().ClosedAsync(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)));

    private Task<T> ShiftsAsync<T>(BizActor actor, Func<ShiftService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<ShiftService>()));

    private Task<ItemDto> ItemAsync(BizActor actor, string name, decimal gross, string rate) => app.AsAsync(actor, sp =>
        sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name, SalesPrice = gross, PriceMode = PriceMode.Gross, RateClass = rate }));

    private Task<PosSaleDto> SellAsync(BizActor actor, PosRegisterDto till, PosTenderInput tender, params ItemDto[] items) => app.AsAsync(actor, sp => sp.GetRequiredService<SaleService>().CompleteAsync(
        new PosSaleInput { RegisterId = till.Id, Lines = [.. items.Select(i => new PosSaleLineInput { ItemId = i.Id, Quantity = 1m })], Payments = [tender] }, Guid.CreateVersion7().ToString("D")));
}
