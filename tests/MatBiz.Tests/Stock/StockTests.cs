using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Audit;
using MatBiz.Stock;
using MatBiz.Stock.Models;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Stock;

/// <summary>Receipts, issues, transfers, counts and reorder levels against a real PostgreSQL (W-01; the first two are ports of generation 2's <c>StockTests</c>).</summary>
[Collection(StockCollection.Name)]
public sealed class StockTests(StockFactory app)
{
    [DatabaseFact]
    public async Task Purchasing_brings_goods_in_sales_reserves_and_takes_them_out()
    {
        var (company, admin) = await app.CompanyAsync("Lager A");
        await app.IssueOnOrderAsync(company.Id);
        var fender = await app.ItemAsync(admin, "Fender 60 cm");
        var service = await app.ServiceAsync(admin);
        await app.StockAsync(admin, s => s.SetReorderLevelAsync(fender.Id, new ReorderInput { ReorderLevel = 5m, TargetLevel = 20m }));

        // purchasing: 10 received (as W-03 will book them), sent twice
        var source = new StockSource("purchasing.order", Guid.NewGuid(), "BE-0001");
        for (var turn = 0; turn < 2; turn++)
        {
            var result = await app.AsAsync(TestActors.System(company.Id), sp =>
                sp.GetRequiredService<IStockBooking>().BookAsync(source, "receipt-1", [new StockBookingLine(fender.Id, 10m, 18m)]));
            Assert.Equal((turn == 0, turn == 0 ? 1 : 0), (result.Booked, result.MovementIds.Count));
        }

        Assert.Equal((10m, 0m, 10m), Figures(await app.LevelAsync(admin, fender.Id)));

        // sales: 8 fenders and an hour of work; confirmed reserves the fenders only, completed takes them out
        var order = await app.ConfirmedAsync(admin, (fender, 8m), (service, 1m));
        Assert.Equal((10m, 8m, 2m), Figures(await app.LevelAsync(admin, fender.Id)));
        Assert.Null(await app.StockAsync(admin, s => s.LevelAsync(service.Id)));
        var held = Assert.Single((await app.StockAsync(admin, s => s.ReservationsAsync(ListRequest.Default, fender.Id))).Items);
        Assert.Equal((order.Id, order.Number, 8m), (held.OrderId, held.OrderNumber, held.Quantity));

        await app.ActAsync(admin, order, OrderActions.Complete);
        await app.DispatchAsync();
        var level = await app.LevelAsync(admin, fender.Id);
        Assert.Equal((2m, 0m, 2m), Figures(level));
        Assert.True(level.IsLow);

        // delivered again, nothing is booked twice
        var completed = await app.EnvelopeAsync(company, SalesEvents.OrderCompleted, order.Id);
        await app.DeliverAsync(company, completed);
        Assert.Equal(2m, (await app.LevelAsync(admin, fender.Id)).OnHand);

        // low when the level was set (nothing in stock yet), and again after the order took the goods
        Assert.Equal(2, (await app.EventsAsync(company.Id, StockEvents.LevelLow)).Count);
        var journal = (await app.StockAsync(admin, s => s.MovementsAsync(ListRequest.Default, fender.Id))).Items;
        Assert.Equal([(StockMovementKind.Issue, -8m, 2m), (StockMovementKind.Receipt, 10m, 10m)], journal.Select(m => (m.Kind, m.Quantity, m.Balance)));
        Assert.Equal((SalesDocuments.Order, (Guid?)order.Id, order.Number), (journal[0].ReferenceType, journal[0].ReferenceId, journal[0].ReferenceLabel));

        // by hand: no more out than there is; a count books the difference
        var refusal = await StockFactory.RefusedAsync("below_zero", () => app.BookAsync(admin, fender.Id, -5m));
        Assert.Equal(nameof(BookingInput.Quantity), refusal.Field);
        var count = await app.StockAsync(admin, s => s.CountAsync(new CountInput { ItemId = fender.Id, Counted = 3m }));
        Assert.Equal((StockMovementKind.Adjustment, 1m, 3m), (count.Kind, count.Quantity, count.Balance));
        await StockFactory.RefusedAsync("nothing_to_book", () => app.StockAsync(admin, s => s.CountAsync(new CountInput { ItemId = fender.Id, Counted = 3m })));
    }

    [DatabaseFact]
    public async Task Goods_move_between_warehouses_and_the_source_never_goes_below_zero()
    {
        var (company, admin) = await app.CompanyAsync("Lager B");
        var line = await app.ItemAsync(admin, "Leine 10 m");
        var (main, north) = await app.TwoLocationsAsync(admin);
        Assert.True(main.IsDefault);
        await app.BookAsync(admin, line.Id, 4m, 2m);

        Task<MovementDto> Move(decimal quantity) => app.StockAsync(admin, s =>
            s.TransferAsync(new TransferInput { ItemId = line.Id, FromLocationId = main.Id, ToLocationId = north.Id, Quantity = quantity }));
        var refusal = await StockFactory.RefusedAsync("below_zero", () => Move(5m));
        Assert.Equal(nameof(TransferInput.Quantity), refusal.Field);
        var moved = await Move(3m);
        Assert.Equal((StockMovementKind.Transfer, -3m, 1m, north.Name), (moved.Kind, moved.Quantity, moved.Balance, moved.ReferenceLabel));

        var level = await app.LevelAsync(admin, line.Id);
        Assert.Equal(4m, level.OnHand);
        Assert.Equal([("HL", 1m), ("NORD", 3m)], level.Locations.Select(l => (l.Code, l.OnHand)));

        // a transfer changes nothing of what the goods cost, and is one pair of lines or none
        Assert.Equal(2m, level.AverageCost);
        Assert.Equal(3, await app.DbAsync(company.Id, db => db.StockMovement.CountAsync(m => m.ItemId == line.Id)));
        await StockFactory.RefusedAsync("same_location", () => app.StockAsync(admin, s =>
            s.TransferAsync(new TransferInput { ItemId = line.Id, FromLocationId = main.Id, ToLocationId = main.Id, Quantity = 1m })));
        await StockFactory.RefusedAsync("quantity", () => Move(-1m));
    }

    [DatabaseFact]
    public async Task What_makes_no_sense_is_refused_at_its_field()
    {
        var (_, admin) = await app.CompanyAsync("Eingaben");
        var item = await app.ItemAsync(admin);
        var service = await app.ServiceAsync(admin);
        var untracked = await app.ItemAsync(admin, "Schrauben", tracks: false);

        async Task Refused(string code, string field, BookingInput input) =>
            Assert.Equal(field, (await StockFactory.RefusedAsync(code, () => app.StockAsync(admin, s => s.BookAsync(input)))).Field);
        await Refused("required", nameof(BookingInput.ItemId), new BookingInput { Quantity = 1m });
        await Refused("unknown_item", nameof(BookingInput.ItemId), new BookingInput { ItemId = Guid.NewGuid(), Quantity = 1m });
        await Refused("not_tracked", nameof(BookingInput.ItemId), new BookingInput { ItemId = service.Id, Quantity = 1m });
        await Refused("not_tracked", nameof(BookingInput.ItemId), new BookingInput { ItemId = untracked.Id, Quantity = 1m });
        await Refused("required", nameof(BookingInput.Quantity), new BookingInput { ItemId = item.Id });
        await Refused("quantity", nameof(BookingInput.Quantity), new BookingInput { ItemId = item.Id, Quantity = 0m });
        await Refused("quantity", nameof(BookingInput.Quantity), new BookingInput { ItemId = item.Id, Quantity = 0.0004m });
        await Refused("quantity", nameof(BookingInput.Quantity), new BookingInput { ItemId = item.Id, Quantity = 10_000_001m });
        await Refused("cost", nameof(BookingInput.UnitCost), new BookingInput { ItemId = item.Id, Quantity = 1m, UnitCost = -1m });
        await Refused("date", nameof(BookingInput.MovementDate), new BookingInput { ItemId = item.Id, Quantity = 1m, MovementDate = DateOnly.FromDateTime(app.Clock.GetUtcNow().UtcDateTime).AddDays(2) });
        await Refused("unknown_location", nameof(BookingInput.LocationId), new BookingInput { ItemId = item.Id, Quantity = 1m, LocationId = Guid.NewGuid() });
        await Refused("too_long", nameof(BookingInput.Note), new BookingInput { ItemId = item.Id, Quantity = 1m, Note = new string('x', 501) });

        // quantities have three places
        Assert.Equal(1.235m, (await app.BookAsync(admin, item.Id, 1.2345m)).Quantity);
    }

    [DatabaseFact]
    public async Task The_average_moves_with_receipts_that_have_a_cost_only()
    {
        var (company, admin) = await app.CompanyAsync("Durchschnitt");
        var item = await app.ItemAsync(admin, purchase: 7m);

        // no receipt with a cost yet: the purchase price of the item stands for it
        await app.BookAsync(admin, item.Id, 1m);
        Assert.Equal((7m, 7m), Value(await app.LevelAsync(admin, item.Id)));

        await app.BookAsync(admin, item.Id, -1m);
        await app.BookAsync(admin, item.Id, 10m, 10m);
        await app.BookAsync(admin, item.Id, 5m, 13m);
        Assert.Equal((11m, 165m), Value(await app.LevelAsync(admin, item.Id)));
        await app.BookAsync(admin, item.Id, -5m);
        await app.BookAsync(admin, item.Id, 5m);
        Assert.Equal((11m, 165m), Value(await app.LevelAsync(admin, item.Id)));

        // below zero through an order: the next receipt starts the average anew
        await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<IStockBooking>().BookAsync(new StockSource("test.issue", Guid.NewGuid(), "T-1"), "1", [new StockBookingLine(item.Id, -20m)]));
        Assert.Equal(-5m, (await app.LevelAsync(admin, item.Id)).OnHand);
        await app.BookAsync(admin, item.Id, 8m, 20m);
        Assert.Equal((20m, 60m), Value(await app.LevelAsync(admin, item.Id)));
    }

    [DatabaseFact]
    public async Task The_first_receipt_with_a_cost_mixes_with_what_lay_there_at_the_purchase_price()
    {
        var (company, admin) = await app.CompanyAsync("Anfangsbestand");
        var dear = await app.ItemAsync(admin, "Teuer", purchase: 10m);
        var cheap = await app.ItemAsync(admin, "Billig", purchase: 10m);
        var unknown = await app.ItemAsync(admin, "Ohne Preis");
        foreach (var item in new[] { dear, cheap, unknown })
        {
            await app.BookAsync(admin, item.Id, 100m);
        }

        Assert.Equal((10m, 1000m), Value(await app.LevelAsync(admin, dear.Id)));
        await app.BookAsync(admin, dear.Id, 1m, 20m);
        var level = await app.LevelAsync(admin, dear.Id);
        Assert.Equal((10.099010m, 1020m), (level.AverageCost, Math.Round(level.Value!.Value, 2)));

        // the same whoever books: without the right for purchase prices the average is right, and still nobody sees it
        var staff = TestActors.Person(company.Id, StockFactory.Staff);
        await app.AsAsync(staff, sp => sp.GetRequiredService<IStockBooking>().BookAsync(new StockSource("test.receipt", Guid.NewGuid(), "T-1"), "1", [new StockBookingLine(cheap.Id, 1m, 5m)]));
        level = await app.LevelAsync(admin, cheap.Id);
        Assert.Equal((9.950495m, 1005m), (level.AverageCost, Math.Round(level.Value!.Value, 2)));
        Assert.Equal((null, null), Value(await app.LevelAsync(staff, cheap.Id)));

        // nobody knows what it cost: the first cost anybody names counts for all of it
        await app.BookAsync(admin, unknown.Id, 1m, 20m);
        Assert.Equal((20m, 2020m), Value(await app.LevelAsync(admin, unknown.Id)));
    }

    [DatabaseFact]
    public async Task A_booking_that_is_done_answers_also_when_the_caller_has_gone()
    {
        var (_, admin) = await app.CompanyAsync("Abgebrochen");
        var item = await app.ItemAsync(admin);
        using var gone = new CancellationTokenSource();
        Task<MovementDto> Book() => app.StockAsync(admin, s => s.BookAsync(new BookingInput { ItemId = item.Id, Quantity = 5m }, gone.Token));
        app.Commits.Next(gone.Cancel);
        var booked = await Book();
        Assert.Equal((true, 5m, 5m), (gone.IsCancellationRequested, booked.Quantity, booked.Balance));

        // gone before it was done: nothing is booked
        await Assert.ThrowsAnyAsync<OperationCanceledException>(Book);
        Assert.Equal(5m, (await app.LevelAsync(admin, item.Id)).OnHand);
    }

    [DatabaseFact]
    public async Task The_history_of_the_item_shows_its_levels_only_to_whoever_reads_the_stock()
    {
        var (company, admin) = await app.CompanyAsync("Verlauf");
        var item = await app.ItemAsync(admin);
        await app.StockAsync(admin, s => s.SetReorderLevelAsync(item.Id, new ReorderInput { ReorderLevel = 5m, TargetLevel = 20m }));
        async Task<IReadOnlyList<string>> Fields(params string[] rights) =>
            [.. (await app.AsAsync(TestActors.Person(company.Id, rights), sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(StockModule.ItemType, item.Id))))
                .Items.SelectMany(e => e.Changes).Select(c => c.Field).Where(f => f is nameof(StockSetting.ReorderLevel) or nameof(StockSetting.TargetLevel)).Order()];
        Assert.Equal([nameof(StockSetting.ReorderLevel), nameof(StockSetting.TargetLevel)], await Fields(ItemsModule.Read, StockModule.Read));
        Assert.Empty(await Fields(ItemsModule.Read));
    }

    [DatabaseFact]
    public async Task Falling_below_the_reorder_level_is_one_event_until_it_recovers()
    {
        var (company, admin) = await app.CompanyAsync("Meldebestand");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m);
        var level = await app.StockAsync(admin, s => s.SetReorderLevelAsync(item.Id, new ReorderInput { ReorderLevel = 5m, TargetLevel = 12m }));
        Assert.False(level.IsLow);
        Task<int> Lows() => app.EventsAsync(company.Id, StockEvents.LevelLow).ContinueWith(e => e.Result.Count, TaskScheduler.Default);
        Assert.Equal(0, await Lows());

        await app.BookAsync(admin, item.Id, -6m);
        Assert.Equal(1, await Lows());
        await app.BookAsync(admin, item.Id, -1m);
        await app.BookAsync(admin, item.Id, 1m);
        Assert.Equal(1, await Lows());
        Assert.True((await app.LevelAsync(admin, item.Id)).IsLow);

        await app.BookAsync(admin, item.Id, 6m);
        Assert.False((await app.LevelAsync(admin, item.Id)).IsLow);
        await app.BookAsync(admin, item.Id, -6m);
        Assert.Equal(2, await Lows());
        var payload = (await app.EventsAsync(company.Id, StockEvents.LevelLow))[^1].Payload;
        Assert.Equal((item.Id, 4m), (payload.GetProperty("itemAppId").GetGuid(), payload.GetProperty("onHand").GetDecimal()));

        // the level is that of the item, not of a location: a transfer changes nothing, the sum does
        var main = Assert.Single(await app.LocationsAsync(admin, l => l.ListAsync()));
        var north = await app.LocationsAsync(admin, l => l.SaveAsync(new LocationInput { Code = "NORD", Name = "Nordlager" }));
        var spread = await app.ItemAsync(admin, "Verteilt");
        await app.BookAsync(admin, spread.Id, 4m, location: main.Id);
        await app.BookAsync(admin, spread.Id, 4m, location: north.Id);
        Assert.False((await app.StockAsync(admin, s => s.SetReorderLevelAsync(spread.Id, new ReorderInput { ReorderLevel = 5m }))).IsLow);
        await app.StockAsync(admin, s => s.TransferAsync(new TransferInput { ItemId = spread.Id, FromLocationId = main.Id, ToLocationId = north.Id, Quantity = 3m }));
        Assert.False((await app.LevelAsync(admin, spread.Id)).IsLow);
        Assert.Equal(2, await Lows());
        await app.BookAsync(admin, spread.Id, -4m, location: north.Id);
        Assert.Equal((4m, true), ((await app.LevelAsync(admin, spread.Id)).OnHand, (await app.LevelAsync(admin, spread.Id)).IsLow));
        var lows = await app.EventsAsync(company.Id, StockEvents.LevelLow);
        Assert.Equal((3, spread.Id, 4m), (lows.Count, lows[^1].Payload.GetProperty("itemAppId").GetGuid(), lows[^1].Payload.GetProperty("onHand").GetDecimal()));

        await StockFactory.RefusedAsync("target_below", () => app.StockAsync(admin, s => s.SetReorderLevelAsync(item.Id, new ReorderInput { ReorderLevel = 5m, TargetLevel = 4m })));

        // bookings never make the revision of the level old, another change does
        await app.StockAsync(admin, s => s.SetReorderLevelAsync(item.Id, new ReorderInput { ReorderLevel = 3m, Revision = level.Revision }));
        await StockFactory.RefusedAsync("conflict", () => app.StockAsync(admin, s => s.SetReorderLevelAsync(item.Id, new ReorderInput { ReorderLevel = 2m, Revision = level.Revision })));
    }

    [DatabaseFact]
    public async Task The_journal_cannot_be_changed_or_deleted()
    {
        var (company, admin) = await app.CompanyAsync("Journal");
        var item = await app.ItemAsync(admin);
        var booked = await app.BookAsync(admin, item.Id, 3m);
        await app.DbAsync(company.Id, async db =>
        {
            var movement = await db.StockMovement.SingleAsync(m => m.AppId == booked.Id);
            movement.Quantity = 5m;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            db.StockMovement.Remove(await db.StockMovement.SingleAsync(m => m.AppId == booked.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            Assert.Equal(3m, (await db.StockMovement.AsNoTracking().SingleAsync(m => m.AppId == booked.Id)).Quantity);
            return 0;
        });

        // the item is renamed and deleted: the journal still says what it was called
        await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().DeleteAsync(item.Id));
        var line = Assert.Single((await app.StockAsync(admin, s => s.MovementsAsync(ListRequest.Default))).Items);
        Assert.Equal((item.Number, item.Name), (line.ItemNumber, line.ItemName));
    }

    [DatabaseFact]
    public async Task The_list_shows_an_item_at_each_location_and_the_figures_count_it_once()
    {
        var (_, admin) = await app.CompanyAsync("Liste");
        var (main, north) = await app.TwoLocationsAsync(admin);
        var amplifier = await app.ItemAsync(admin, "Verstaerker");
        var cable = await app.ItemAsync(admin, "Kabel");
        var empty = await app.ItemAsync(admin, "Nie gesehen");
        await app.BookAsync(admin, amplifier.Id, 4m, 100m, main.Id);
        await app.BookAsync(admin, amplifier.Id, 1m, 100m, north.Id);
        app.Clock.Advance(TimeSpan.FromDays(10));
        await app.BookAsync(admin, cable.Id, 2m, 5m, main.Id);
        await app.StockAsync(admin, s => s.SetReorderLevelAsync(cable.Id, new ReorderInput { ReorderLevel = 3m }));
        await app.ConfirmedAsync(admin, (cable, 6m));

        async Task<IReadOnlyList<string>> Rows(params (string Name, string Value)[] filters) =>
            [.. (await app.StockAsync(admin, s => s.ListAsync(ListRequest.Default with { Filters = filters.ToDictionary(f => f.Name, f => f.Value) }))).Items
                .Select(r => $"{r.ItemName}@{r.LocationCode}:{r.OnHand:0}/{r.Reserved:0}/{r.Available:0}")];
        Assert.Equal(["Kabel@HL:2/6/-4", "Nie gesehen@:0/0/0", "Verstaerker@HL:4/0/4", "Verstaerker@NORD:1/0/1"], await Rows());
        Assert.Equal(["Verstaerker@NORD:1/0/1"], await Rows(("location", "NORD")));
        Assert.Equal(["Kabel@HL:2/6/-4"], await Rows(("show", "low")));
        Assert.Equal(["Kabel@HL:2/6/-4"], await Rows(("show", "reserved")));
        Assert.Equal(["Kabel@HL:2/6/-4"], await Rows(("show", "moved")));
        var searched = await app.StockAsync(admin, s => s.ListAsync(ListRequest.Default with { Search = cable.Number }));
        Assert.Equal((4, 1), (searched.Total, searched.Matching));
        var second = await app.StockAsync(admin, s => s.ListAsync(ListRequest.Default with { Page = 2, PageSize = 3 }));
        Assert.Equal((2, 3, "NORD"), (second.Page, second.PageSize, Assert.Single(second.Items).LocationCode));

        var sum = await app.StockAsync(admin, s => s.SummaryAsync());
        Assert.Equal((510m, 3, 2, 1, 1), (sum.Value, sum.TrackedItems, sum.ItemsOnHand, sum.BelowReorderLevel, sum.Shortages));
        Assert.Equal((1, 1, 30m), (sum.ReservedLines, sum.ReservedOrders, sum.ReservedValue));
        Assert.Equal([("HL", 410m), ("NORD", 100m)], sum.Locations.Select(l => (l.Code, l.Value!.Value)));
        Assert.NotNull(empty);
    }

    [DatabaseFact]
    public async Task Every_service_asks_for_its_right_itself()
    {
        var (company, admin) = await app.CompanyAsync("Rechte");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 1m);
        var reader = TestActors.Person(company.Id, StockModule.Read);
        var nobody = TestActors.Person(company.Id);
        Assert.Equal(1m, (await app.LevelAsync(reader, item.Id)).OnHand);
        await StockFactory.RefusedAsync("forbidden", () => app.LevelAsync(nobody, item.Id));
        await StockFactory.RefusedAsync("forbidden", () => app.StockAsync(nobody, s => s.ListAsync(ListRequest.Default)));
        await StockFactory.RefusedAsync("forbidden", () => app.StockAsync(nobody, s => s.SummaryAsync()));
        await StockFactory.RefusedAsync("forbidden", () => app.StockAsync(nobody, s => s.MovementsAsync(ListRequest.Default)));
        await StockFactory.RefusedAsync("forbidden", () => app.StockAsync(nobody, s => s.ReservationsAsync(ListRequest.Default)));
        await StockFactory.RefusedAsync("forbidden", () => app.StockAsync(nobody, s => s.PickAsync(null)));
        await StockFactory.RefusedAsync("forbidden", () => app.LocationsAsync(nobody, l => l.ListAsync()));
        await StockFactory.RefusedAsync("forbidden", () => app.StocktakesAsync(nobody, t => t.ListAsync(ListRequest.Default)));
        await StockFactory.RefusedAsync("forbidden", () => app.BookAsync(reader, item.Id, 1m));
        await StockFactory.RefusedAsync("forbidden", () => app.StockAsync(reader, s => s.CountAsync(new CountInput { ItemId = item.Id, Counted = 2m })));
        await StockFactory.RefusedAsync("forbidden", () => app.StockAsync(reader, s => s.TransferAsync(new TransferInput { ItemId = item.Id })));
        await StockFactory.RefusedAsync("forbidden", () => app.StockAsync(reader, s => s.SetReorderLevelAsync(item.Id, new ReorderInput())));
        await StockFactory.RefusedAsync("forbidden", () => app.LocationsAsync(reader, l => l.SaveAsync(new LocationInput { Code = "X", Name = "X" })));
        await StockFactory.RefusedAsync("forbidden", () => app.StocktakesAsync(reader, t => t.StartAsync(new StocktakeStartInput())));
        await StockFactory.RefusedAsync("forbidden", () => app.StockAsync(reader, async s =>
        {
            await foreach (var row in s.ExportAsync(ListRequest.Default))
            {
                Assert.Fail(row.ItemName);
            }

            return 0;
        }));
    }

    [DatabaseFact]
    public async Task A_company_sees_and_books_only_its_own()
    {
        var (_, first) = await app.CompanyAsync("Eins");
        var (_, second) = await app.CompanyAsync("Zwei");
        var mine = await app.ItemAsync(first);
        var theirs = await app.ItemAsync(second);
        await app.BookAsync(first, mine.Id, 5m);
        await app.BookAsync(second, theirs.Id, 7m);
        var foreign = (await app.LocationsAsync(second, l => l.ListAsync()))[0];
        var here = (await app.LocationsAsync(first, l => l.ListAsync()))[0];

        Assert.Null(await app.StockAsync(first, s => s.LevelAsync(theirs.Id)));
        await StockFactory.RefusedAsync("unknown_item", () => app.BookAsync(first, theirs.Id, 1m));
        await StockFactory.RefusedAsync("unknown_location", () => app.BookAsync(first, mine.Id, 1m, location: foreign.Id));
        await StockFactory.RefusedAsync("unknown_location", () => app.StockAsync(first, s =>
            s.TransferAsync(new TransferInput { ItemId = mine.Id, FromLocationId = here.Id, ToLocationId = foreign.Id, Quantity = 1m })));
        await StockFactory.RefusedAsync("unknown_location", () => app.StocktakesAsync(first, t => t.StartAsync(new StocktakeStartInput { LocationId = foreign.Id })));
        await StockFactory.RefusedAsync("not_found", () => app.LocationsAsync(first, l => l.SaveAsync(new LocationInput { Id = foreign.Id, Code = "HL", Name = "Meins" })));
        await StockFactory.RefusedAsync("unknown_item", () => app.StockAsync(first, s => s.SetReorderLevelAsync(theirs.Id, new ReorderInput { ReorderLevel = 1m })));
        Assert.Equal(mine.Id, Assert.Single((await app.StockAsync(first, s => s.MovementsAsync(ListRequest.Default))).Items).ItemId);
        Assert.Equal(7m, (await app.LevelAsync(second, theirs.Id)).OnHand);
    }

    private static (decimal OnHand, decimal Reserved, decimal Available) Figures(StockLevelDto level) => (level.OnHand, level.Reserved, level.Available);

    private static (decimal? Average, decimal? Value) Value(StockLevelDto level) => (level.AverageCost, level.Value);
}
