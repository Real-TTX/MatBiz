using System.Text;
using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Data;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Pos.PosFactory;

namespace MatBiz.Tests.Pos;

/// <summary>Opening a till, cash without a sale, and the closing with what was counted.</summary>
[Collection(PosCollection.Name)]
public sealed class PosShiftTests(PosFactory app)
{
    [DatabaseFact]
    public async Task Closing_counts_cash_and_numbers_reports_without_gaps()
    {
        var (admin, till, shift) = await app.OpenAsync();
        var cable = await app.ItemAsync(admin, "Kabel", 11.90m);
        var book = await app.ItemAsync(admin, "Buch", 10.70m, rate: "reduced");
        await app.SellAsync(admin, till, cable, 20m);
        await app.SalesAsync(admin, s => s.CompleteAsync(Basket(till, [Line(cable), Line(book)], new PosTenderInput(TenderKind.Card, 22.60m)), NewKey()));
        var wrong = await app.SellAsync(admin, till, book, 10.70m);
        await app.SalesAsync(admin, s => s.CancelAsync(wrong.Id, new PosCancelInput("Falsch")));

        // cash without a sale, sent twice
        var move = new PosCashInput(CashMoveKind.Deposit, 30m, "Wechselgeld", Guid.CreateVersion7());
        await app.ShiftsAsync(admin, s => s.MoveCashAsync(shift.Id, move));
        await app.ShiftsAsync(admin, s => s.MoveCashAsync(shift.Id, move));
        await app.ShiftsAsync(admin, s => s.MoveCashAsync(shift.Id, new PosCashInput(CashMoveKind.Withdrawal, 50m, "Bank")));
        Assert.Equal("not_enough_cash", await CodeAsync(() => app.ShiftsAsync(admin, s => s.MoveCashAsync(shift.Id, new PosCashInput(CashMoveKind.Withdrawal, 91.91m, "Bank")))));
        var now = (await app.ShiftsAsync(admin, s => s.FindAsync(shift.Id)))!;
        Assert.Equal((91.90m, 6), (now.ExpectedCash, now.Entries));

        // something came since the page was drawn: count again
        Assert.Equal("shift_moved", await CodeAsync(() => app.ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(90m, 5)))));
        Assert.Equal("invalid_amount", await CodeAsync(() => app.ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(-1m)))));

        // a double click closes once
        var reports = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => app.ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(90m)))));
        Assert.All(reports, r => Assert.Equal(1, r.Shift.ClosingNumber));
        var report = await app.ShiftsAsync(admin, s => s.ReportAsync(shift.Id));
        Assert.Equal((91.90m, 90m, -1.90m), (report.Shift.ExpectedCash, report.Shift.CountedCash, report.Shift.Difference));
        Assert.Equal((3, 1, 34.50m, 30m, 4.50m), (report.Sales, report.Cancellations, report.Total, report.Net, report.Tax));
        Assert.Equal([(TenderKind.Cash, 3, 11.90m), (TenderKind.Card, 1, 22.60m)], report.Payments.Select(p => (p.Kind, p.Count, p.Amount)));
        Assert.Equal([(19m, 20m, 3.80m), (7m, 10m, 0.70m)], report.Taxes.Select(t => (t.Percent, t.Net, t.Tax)));
        Assert.Equal((11.90m, 30m, 50m, 2), (report.CashSales, report.Deposits, report.Withdrawals, report.Moves.Count));
        Assert.Equal(("KB-2026-000001", "KB-2026-000004"), (report.FirstNumber, report.LastNumber));

        // a closed shift takes nothing
        Assert.Equal("shift_closed", await CodeAsync(() => app.ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(91m)))));
        Assert.Equal("shift_closed", await CodeAsync(() => app.ShiftsAsync(admin, s => s.MoveCashAsync(shift.Id, new PosCashInput(CashMoveKind.Deposit, 1m, "x")))));
        Assert.Equal("no_open_shift", await CodeAsync(() => app.SellAsync(admin, till, cable, 11.90m)));

        // the next one begins with what was counted, and the number follows; what the first one took in stays
        Assert.Equal(90m, (await app.RegistersAsync(admin, r => r.FindAsync(till.Id)))!.LastCounted);
        var next = await app.ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(90m)));
        await app.SellAsync(admin, till, cable, 11.90m);
        Assert.Equal(2, (await app.ShiftsAsync(admin, s => s.CloseAsync(next.Id, new PosCloseInput(101.90m)))).Shift.ClosingNumber);
        Assert.Equal(34.50m, (await app.ShiftsAsync(admin, s => s.ReportAsync(shift.Id))).Total);

        var (name, csv) = await app.ShiftsAsync(admin, s => s.CsvAsync(shift.Id));
        Assert.Equal("Tagesabschluss-1-2026-06-15-1.csv", name);
        var text = Encoding.UTF8.GetString(csv);
        Assert.Contains("20,00;3,80;23,80;EUR", text, StringComparison.Ordinal);
        Assert.Contains("-1,90", text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_file_of_a_closing_says_which_till_and_when_by_the_clock_of_the_company()
    {
        var (admin, first) = await app.TillAsync();
        await app.CompanyAsAsync(admin, c => c with { TimeZone = "Asia/Tokyo" });
        var till = await app.RegistersAsync(admin, r => r.SaveAsync(new PosRegisterInput { Name = "Theke Nord", Code = "T-2" }));
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        var shift = await app.ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(100m)));
        await app.SellAsync(admin, till, item, 11.90m);
        string At(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo")).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var opened = At(shift.OpenedAt);

        // still open: no number and no time of closing
        var (early, _) = await app.ShiftsAsync(admin, s => s.CsvAsync(shift.Id));
        Assert.Equal($"Tagesabschluss-T_2-{opened[..10]}.csv", early);
        var closed = await app.ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(111.90m)));
        var (name, csv) = await app.ShiftsAsync(admin, s => s.CsvAsync(shift.Id));
        Assert.Equal($"Tagesabschluss-T_2-{opened[..10]}-1.csv", name);
        var rows = Encoding.UTF8.GetString(csv).TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(r => r.TrimEnd('\r')).ToList();
        Assert.StartsWith("Kasse;", rows[0], StringComparison.Ordinal);
        Assert.True(rows.Count > 4);
        Assert.All(rows.Skip(1), r => Assert.StartsWith($"Theke Nord;T-2;1;{opened};{At(closed.Shift.ClosedAt!.Value)};", r, StringComparison.Ordinal));
        Assert.NotEqual(first.Id, till.Id);
    }

    [DatabaseFact]
    public async Task A_till_has_one_open_shift_and_the_form_sent_twice_opens_one()
    {
        var (admin, till) = await app.TillAsync();
        var input = new PosOpenInput(50m, Guid.CreateVersion7());
        var shifts = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => app.ShiftsAsync(admin, s => s.OpenAsync(till.Id, input))));
        Assert.All(shifts, s => Assert.Equal(input.Id, s.Id));
        Assert.Equal("shift_open", await CodeAsync(() => app.ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(0m)))));
        Assert.Equal("shift_open", await CodeAsync(() => app.RegistersAsync(admin, r => r.SaveAsync(new PosRegisterInput { Id = till.Id, Name = "Kasse 1", Code = "1", IsActive = false }))));
        Assert.Equal(1, await app.CountAsync(admin, "pos.\"Shift\""));
        Assert.Equal("code_taken", await CodeAsync(() => app.RegistersAsync(admin, r => r.SaveAsync(new PosRegisterInput { Name = "Zweite", Code = "1" }))));
    }

    [DatabaseFact]
    public async Task What_was_sold_or_closed_cannot_be_changed_by_code()
    {
        var (admin, till, shift) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        await app.SellAsync(admin, till, item, 11.90m);
        await app.ShiftsAsync(admin, s => s.CloseAsync(shift.Id, new PosCloseInput(111.90m)));
        await Assert.ThrowsAnyAsync<Exception>(() => app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<MatBiz.Pos.Data.PosDbContext>();
            (await db.Sale.SingleAsync()).Total = 1m;
            await db.SaveChangesAsync();
        }));
        await Assert.ThrowsAnyAsync<Exception>(() => app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<MatBiz.Pos.Data.PosDbContext>();
            (await db.Shift.SingleAsync()).CountedCash = 1m;
            await db.SaveChangesAsync();
        }));
        Assert.Equal(1, await app.CountAsync(admin, "pos.\"Sale\"", "\"Total\" = 11.90"));
    }

    [DatabaseFact]
    public async Task Quick_keys_are_saved_together()
    {
        var (admin, till) = await app.TillAsync();
        var second = await app.RegistersAsync(admin, r => r.SaveAsync(new PosRegisterInput { Name = "Kasse 2", Code = "2" }));
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        var keys = await app.RegistersAsync(admin, r => r.SaveKeysAsync(till.Id, new PosKeysInput([new PosKeyInput(item.Id, "Kabel kurz", "Hifi", 10, EveryRegister: true), new PosKeyInput(item.Id, null, null, 20)])));
        Assert.Equal([("Kabel kurz", 11.90m, true), ("Kabel", 11.90m, false)], keys.Select(k => (k.Label, k.Price!.Value, k.EveryRegister)));
        Assert.Equal("Kabel kurz", Assert.Single(await app.RegistersAsync(admin, r => r.KeysAsync(second.Id))).Label);
        Assert.Equal("unknown_item", await CodeAsync(() => app.RegistersAsync(admin, r => r.SaveKeysAsync(till.Id, new PosKeysInput([new PosKeyInput(Guid.NewGuid())])))));
        Assert.Equal(2, (await app.RegistersAsync(admin, r => r.KeysAsync(till.Id))).Count);
    }
}
