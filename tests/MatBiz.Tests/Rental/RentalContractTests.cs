using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Rental;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Rental.RentalFactory;

namespace MatBiz.Tests.Rental;

/// <summary>Contracts from the draft to the return (E-12): no piece twice for the same day, every step once, whoever sends it how often.</summary>
[Collection(RentalCollection.Name)]
public sealed class RentalContractTests(RentalFactory app)
{
    [DatabaseFact]
    public async Task Two_reservations_at_once_do_not_both_win()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var (one, two) = (await app.UnitAsync(admin), await app.UnitAsync(admin));

        // the same units in the other order: they are held by their id, so nobody waits for the other one forever
        var drafts = new List<RentalContractDto>();
        for (var i = 0; i < 6; i++)
        {
            drafts.Add(await app.DraftAsync(admin, 7 + (i % 3), 10, RentalCycle.AtEnd, i % 2 == 0 ? [one, two] : [two, one]));
        }

        var results = await Task.WhenAll(drafts.Select(async d =>
        {
            try
            {
                return ((string?)(await app.ContractsAsync(admin, c => c.ReserveAsync(d.Id))).Status.ToString(), (string?)null);
            }
            catch (Contracts.BizException ex)
            {
                return (ex.Code, ex.Field);
            }
        }));
        Assert.Single(results, r => r == ("Reserved", null));
        Assert.Equal(5, results.Count(r => r == ("not_free", nameof(RentalContractDto.Lines))));
        Assert.Equal(0, await app.FreeAsync(admin, one, 10, 10));
        Assert.Equal(1, await app.FreeAsync(admin, one, 11, 20));
    }

    [DatabaseFact]
    public async Task Hand_out_and_return_follow_the_flow()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        await app.ConfigureAsync(company, (RentalModule.DepositRequiredKey, "true"));
        var (tent, bench) = (await app.UnitAsync(admin), await app.UnitAsync(admin, u => u with { Quantity = 5, Deposit = 10m }));
        var draft = await app.DraftAsync(admin, 0, 4, RentalCycle.AtEnd, tent);
        var contract = await app.ContractsAsync(admin, c => c.AddLineAsync(draft.Id, new RentalLineInput { UnitId = bench.Id, Quantity = 2 }));
        Assert.Equal(("not_reserved", null), await RefusalAsync(() => app.HandOutAsync(admin, contract)));
        Assert.Equal("status_not_allowed", await CodeAsync(() => app.ContractsAsync(admin, c => c.CloseAsync(contract.Id))));
        await app.ContractsAsync(admin, c => c.ReserveAsync(contract.Id));

        // 120.00 is suggested: less is not enough
        Assert.Equal(("deposit_missing", nameof(RentalContractDto.Deposits)), await RefusalAsync(() => app.HandOutAsync(admin, contract)));
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 100m);
        Assert.Equal("deposit_missing", await CodeAsync(() => app.HandOutAsync(admin, contract)));
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 20m);
        Assert.Equal("not_out", await CodeAsync(() => app.ReturnAsync(admin, contract)));

        // one after the other
        var (first, second) = (contract.Lines[0].Id, contract.Lines[1].Id);
        var some = await app.HandOutAsync(admin, contract, first);
        Assert.Equal((RentalStatus.Out, (DateOnly?)Today, null), (some.Status, some.Lines[0].HandedOutOn, some.Lines[1].HandedOutOn));
        var back = await app.ReturnAsync(admin, contract, new ReturnInput { Lines = [new ReturnLineInput(first)] });
        Assert.Equal(RentalStatus.Out, back.Status);
        await app.HandOutAsync(admin, contract);
        app.GoTo(Today.AddDays(4));
        var all = await app.ReturnAsync(admin, contract, new ReturnInput { Lines = [new ReturnLineInput(second, RentalReturnState.Damaged, 2, "Latte gebrochen", Block: true)] });
        Assert.Equal((RentalStatus.Returned, RentalReturnState.Damaged, 2, "Latte gebrochen"), (all.Status, all.Lines[1].ReturnState, all.Lines[1].AffectedQuantity, all.Lines[1].ReturnNote));

        // two of five benches are blocked, the others are free
        var now = await app.NowAsync(admin, bench);
        Assert.Equal((true, 2, 3), (now.IsAvailable, now.OutOfService, now.FreeToday));
    }

    [DatabaseFact]
    public async Task A_unit_that_came_back_damaged_is_blocked_and_nowhere_free()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var (kept, blocked, lost) = (await app.UnitAsync(admin), await app.UnitAsync(admin), await app.UnitAsync(admin));
        var contract = await app.OutAsync(admin, 2, RentalCycle.AtEnd, kept, blocked, lost);
        await app.ReturnAsync(admin, contract, new ReturnInput
        {
            Lines = [new(contract.Lines[0].Id, RentalReturnState.Damaged), new(contract.Lines[1].Id, RentalReturnState.Damaged, Block: true), new(contract.Lines[2].Id, RentalReturnState.Missing)],
        });
        Assert.Equal((true, false, false), ((await app.NowAsync(admin, kept)).IsAvailable, (await app.NowAsync(admin, blocked)).IsAvailable, (await app.NowAsync(admin, lost)).IsAvailable));
        var calendar = await app.UnitsAsync(admin, u => u.AvailabilityAsync(Today.AddDays(5), Today.AddDays(9)));
        Assert.Equal((1, 0, 0), (Free(kept), Free(blocked), Free(lost)));
        var draft = await app.DraftAsync(admin, 5, 6, RentalCycle.AtEnd, blocked);
        Assert.Equal(("unit_blocked", nameof(RentalContractDto.Lines)), await RefusalAsync(() => app.ContractsAsync(admin, c => c.ReserveAsync(draft.Id))));

        int Free(RentalUnitDto unit) => calendar.Units.Single(u => u.Id == unit.Id).Free;
    }

    [DatabaseFact]
    public async Task Several_pieces_go_to_several_contracts()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var chairs = await app.UnitAsync(admin, u => u with { Quantity = 3 });
        await app.ReservedAsync(admin, 1, 3, RentalCycle.AtEnd, chairs);
        await app.ReservedAsync(admin, 4, 6, RentalCycle.AtEnd, chairs);

        // one after the other takes the same piece
        Assert.Equal(2, await app.FreeAsync(admin, chairs, 1, 6));
        var draft = await app.DraftAsync(admin, 1, 6, RentalCycle.AtEnd);
        await app.ContractsAsync(admin, c => c.AddLineAsync(draft.Id, new RentalLineInput { UnitId = chairs.Id, Quantity = 2 }));
        await app.ContractsAsync(admin, c => c.ReserveAsync(draft.Id));
        Assert.Equal(0, await app.FreeAsync(admin, chairs, 1, 6));

        // two lines of one contract take pieces from each other, and a line of a reserved one is checked at once
        Assert.Equal(("not_free", nameof(RentalLineInput.Quantity)), await RefusalAsync(() => app.ContractsAsync(admin, c => c.AddLineAsync(draft.Id, new RentalLineInput { UnitId = chairs.Id }))));
        var twice = await app.DraftAsync(admin, 10, 11, RentalCycle.AtEnd, chairs);
        await app.ContractsAsync(admin, c => c.AddLineAsync(twice.Id, new RentalLineInput { UnitId = chairs.Id, Quantity = 3 }));
        Assert.Equal("not_free", await CodeAsync(() => app.ContractsAsync(admin, c => c.ReserveAsync(twice.Id))));
        Assert.Equal(("quantity", nameof(RentalLineInput.Quantity)), await RefusalAsync(() => app.ContractsAsync(admin, c => c.AddLineAsync(twice.Id, new RentalLineInput { UnitId = chairs.Id, Quantity = 4 }))));
    }

    [DatabaseFact]
    public async Task What_is_late_is_not_free_until_it_is_back()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var tent = await app.UnitAsync(admin);
        var contract = await app.OutAsync(admin, 2, RentalCycle.AtEnd, tent);
        app.GoTo(Today.AddDays(5));
        Assert.Equal(0, await app.FreeAsync(admin, tent, 3, 5));
        Assert.True((await app.NowAsync(admin, contract)).IsLate);
        Assert.Equal((0, 1, 0), Of(await app.ContractsAsync(admin, c => c.SummaryAsync())));

        // back three days late: every day counts, unless somebody says so
        var back = await app.ReturnAsync(admin, contract);
        Assert.Equal((Today.AddDays(5), 200m), (back.ToDate, back.Rent));
        Assert.Equal(1, await app.FreeAsync(admin, tent, 5, 5));
        Assert.Equal((0, 0, 0), Of(await app.ContractsAsync(admin, c => c.SummaryAsync())));

        static (int, int, int) Of(RentalSummaryDto summary) => (summary.ReturnsToday, summary.Late, summary.HandOutsToday);
    }

    [DatabaseFact]
    public async Task An_early_return_is_charged_as_somebody_says()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var (one, two) = (await app.UnitAsync(admin), await app.UnitAsync(admin));
        var agreed = await app.OutAsync(admin, 9, RentalCycle.AtEnd, one);
        var shorter = await app.OutAsync(admin, 9, RentalCycle.AtEnd, two);
        app.GoTo(Today.AddDays(1));
        Assert.Equal((Today.AddDays(9), 350m), Of(await app.ReturnAsync(admin, agreed)));
        Assert.Equal(("charge_until", nameof(ReturnInput.ChargeUntil)), await RefusalAsync(() => app.ReturnAsync(admin, shorter, new ReturnInput { ChargeUntil = Today.AddDays(10) })));
        Assert.Equal(("day", nameof(ReturnInput.Date)), await RefusalAsync(() => app.ReturnAsync(admin, shorter, new ReturnInput { Date = Today.AddDays(2) })));
        Assert.Equal((Today.AddDays(1), 100m), Of(await app.ReturnAsync(admin, shorter, new ReturnInput { ChargeUntil = Today.AddDays(1) })));

        // free again from the next day on, also the one that is paid for longer
        Assert.Equal((1, 1), (await app.FreeAsync(admin, one, 2, 9), await app.FreeAsync(admin, two, 2, 9)));

        static (DateOnly, decimal) Of(RentalContractDto contract) => (contract.ToDate, contract.Rent);
    }

    [DatabaseFact]
    public async Task A_contract_is_made_longer_when_the_unit_is_free()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var tent = await app.UnitAsync(admin);
        var contract = await app.OutAsync(admin, 2, RentalCycle.AtEnd, tent);
        await app.ReservedAsync(admin, 6, 8, RentalCycle.AtEnd, tent);
        var line = contract.Lines[0];
        Assert.Equal(("not_free", nameof(RentalLineInput.ToDate)), await RefusalAsync(() => ToAsync(6)));
        Assert.Equal((Today.AddDays(5), 200m), ((await ToAsync(5)).ToDate, (await app.NowAsync(admin, contract)).Rent));
        Assert.Equal(("days_by_line", nameof(RentalContractInput.ToDate)), await RefusalAsync(() => app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { ToDate = Today.AddDays(4) }, contract.Id))));
        Assert.Equal("lines_fixed", await CodeAsync(() => app.ContractsAsync(admin, c => c.ChangeLineAsync(contract.Id, line.Id, new RentalLineInput { UnitId = tent.Id, FromDate = Today.AddDays(1) }))));

        Task<RentalContractDto> ToAsync(int day) => app.ContractsAsync(admin, c => c.ChangeLineAsync(contract.Id, line.Id, new RentalLineInput { UnitId = tent.Id, ToDate = Today.AddDays(day) }));
    }

    [DatabaseFact]
    public async Task A_reserved_contract_moves_only_to_days_that_are_free()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var tent = await app.UnitAsync(admin);
        await app.ReservedAsync(admin, 10, 12, RentalCycle.AtEnd, tent);
        var contract = await app.ReservedAsync(admin, 1, 3, RentalCycle.AtEnd, tent);
        Assert.Equal(("not_free", nameof(RentalContractInput.ToDate)), await RefusalAsync(() => MoveAsync(8, 10)));
        Assert.Equal((Today.AddDays(1), Today.AddDays(3)), Days(await app.NowAsync(admin, contract)));
        var moved = await MoveAsync(2, 9);
        Assert.Equal((Today.AddDays(2), Today.AddDays(9)), Days(moved));
        Assert.Equal((Today.AddDays(2), Today.AddDays(9)), (moved.Lines[0].FromDate, moved.Lines[0].ToDate));
        Assert.Equal(1, await app.FreeAsync(admin, tent, 1, 1));

        // the customer stands
        var other = await app.CustomerAsync(admin);
        Assert.Equal("contact_fixed", await CodeAsync(() => app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { ContactId = other }, contract.Id))));

        Task<RentalContractDto> MoveAsync(int from, int to) =>
            app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { FromDate = Today.AddDays(from), ToDate = Today.AddDays(to) }, contract.Id));

        static (DateOnly, DateOnly) Days(RentalContractDto dto) => (dto.FromDate, dto.ToDate);
    }

    [DatabaseFact]
    public async Task A_step_sent_twice_happens_once_and_an_old_page_is_refused()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var tent = await app.UnitAsync(admin);
        var draft = await app.DraftAsync(admin, 0, 2, RentalCycle.AtEnd);
        var line = new RentalLineInput { Id = Guid.CreateVersion7(), UnitId = tent.Id };
        for (var i = 0; i < 2; i++)
        {
            await app.ContractsAsync(admin, c => c.AddLineAsync(draft.Id, line));
        }

        Assert.Single((await app.NowAsync(admin, draft)).Lines);

        // the page from before the line does not reserve what it never showed
        Assert.Equal("conflict", await CodeAsync(() => app.ContractsAsync(admin, c => c.ReserveAsync(draft.Id, draft.Revision))));
        var seen = (await app.NowAsync(admin, draft)).Revision;
        var reserved = await app.ContractsAsync(admin, c => c.ReserveAsync(draft.Id, seen));
        Assert.Equal(reserved.Revision, (await app.ContractsAsync(admin, c => c.ReserveAsync(draft.Id, seen))).Revision);
        Assert.Equal("conflict", await CodeAsync(() => app.ContractsAsync(admin, c => c.HandOutAsync(draft.Id, null, seen))));
        var outNow = await app.ContractsAsync(admin, c => c.HandOutAsync(draft.Id, null, reserved.Revision));
        Assert.Equal(outNow.Revision, (await app.ContractsAsync(admin, c => c.HandOutAsync(draft.Id, null, reserved.Revision))).Revision);
        var damaged = new ReturnInput { Revision = outNow.Revision, Lines = [new ReturnLineInput(line.Id!.Value, RentalReturnState.Damaged, Note: "Riss")] };
        var back = await app.ReturnAsync(admin, draft, damaged);
        Assert.Equal(back.Revision, (await app.ReturnAsync(admin, draft, damaged)).Revision);

        // said otherwise it would be lost
        Assert.Equal("already_returned", await CodeAsync(() => app.ReturnAsync(admin, draft, damaged with { Lines = [new ReturnLineInput(line.Id.Value)] })));
    }

    [DatabaseFact]
    public async Task A_contract_keeps_its_prices_and_a_new_one_takes_those_of_now()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var tent = await app.UnitAsync(admin);
        var before = await app.DraftAsync(admin, 1, 2, RentalCycle.AtEnd, tent);
        await app.UnitsAsync(admin, u => u.SaveAsync(new RentalUnitInput { Name = tent.Name, DayPrice = 70m }, tent.Id));
        Assert.Equal(100m, (await app.NowAsync(admin, before)).Rent);
        Assert.Equal((140m, null), Of(await app.DraftAsync(admin, 5, 6, RentalCycle.AtEnd, tent)));

        static (decimal, decimal?) Of(RentalContractDto contract) => (contract.Rent, contract.SuggestedDeposit);
    }

    [DatabaseFact]
    public async Task A_cancelled_contract_gives_its_units_back()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var tent = await app.UnitAsync(admin);
        var contract = await app.ReservedAsync(admin, 1, 3, RentalCycle.AtEnd, tent);
        Assert.Equal("not_draft", await CodeAsync(() => app.ContractsAsync(admin, async c => { await c.DeleteAsync(contract.Id); return 0; })));
        Assert.Equal("last_line", await CodeAsync(() => app.ContractsAsync(admin, c => c.RemoveLineAsync(contract.Id, contract.Lines[0].Id))));
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 100m);
        Assert.Equal("deposit_open", await CodeAsync(() => app.ContractsAsync(admin, c => c.CancelAsync(contract.Id))));
        await app.DepositAsync(admin, contract, RentalDepositKind.Refunded, 100m);
        var gone = await app.ContractsAsync(admin, c => c.CancelAsync(contract.Id, "Fest abgesagt"));
        Assert.Equal((RentalStatus.Cancelled, "Fest abgesagt"), (gone.Status, gone.CancelReason));
        Assert.Equal(1, await app.FreeAsync(admin, tent, 1, 3));
        Assert.Equal("unit_used", await CodeAsync(() => app.UnitsAsync(admin, async u => { await u.DeleteAsync(tent.Id); return 0; })));

        // once something is out there is no way back to nothing
        var other = await app.OutAsync(admin, 2, RentalCycle.AtEnd, tent);
        Assert.Equal("status_not_allowed", await CodeAsync(() => app.ContractsAsync(admin, c => c.CancelAsync(other.Id))));
    }

    [DatabaseFact]
    public async Task A_day_is_the_day_of_the_company()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        await app.MasterAsync(admin, c => c with { TimeZone = "Pacific/Auckland" });

        // ten in the morning UTC is still the 15th there, thirteen o'clock is the 16th
        app.Clock.AdjustTime(new DateTimeOffset(2026, 6, 15, 13, 0, 0, TimeSpan.Zero));
        var contract = await app.OutAsync(admin, 3, RentalCycle.AtEnd, await app.UnitAsync(admin));
        Assert.Equal(Today.AddDays(1), contract.Lines[0].HandedOutOn);
    }

    [DatabaseFact]
    public async Task A_period_that_is_over_is_not_handed_out()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        app.GoTo(Today.AddDays(2));
        Assert.Equal("period_over", await CodeAsync(() => app.HandOutAsync(admin, contract)));
    }

    [DatabaseFact]
    public async Task A_unit_says_what_is_missing_at_its_field()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        Assert.Equal(("required", nameof(RentalUnitInput.Name)), await RefusalAsync(() => app.UnitAsync(admin, u => u with { Name = " " })));
        Assert.Equal(("required", nameof(RentalUnitInput.DayPrice)), await RefusalAsync(() => app.UnitAsync(admin, u => u with { DayPrice = null })));
        Assert.Equal(("price", nameof(RentalUnitInput.WeekPrice)), await RefusalAsync(() => app.UnitAsync(admin, u => u with { WeekPrice = 1.005m })));
        Assert.Equal(("quantity", nameof(RentalUnitInput.OutOfService)), await RefusalAsync(() => app.UnitAsync(admin, u => u with { OutOfService = 2 })));
        Assert.Equal(("item_not_found", nameof(RentalUnitInput.ItemId)), await RefusalAsync(() => app.UnitAsync(admin, u => u with { ItemId = Guid.CreateVersion7() })));
    }
}
