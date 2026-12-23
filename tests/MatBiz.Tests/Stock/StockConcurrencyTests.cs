using MatBiz.Contracts.Items;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Items.Business;
using MatBiz.Stock.Business;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Stock;

/// <summary>Bookings at the same moment (W-01): nothing is lost, nothing is booked twice, nobody waits for each other in a circle.</summary>
[Collection(StockCollection.Name)]
public sealed class StockConcurrencyTests(StockFactory app)
{
    [DatabaseFact]
    public async Task Two_bookings_at_once_lose_nothing()
    {
        var (company, admin) = await app.CompanyAsync("Gleichzeitig");
        var item = await app.ItemAsync(admin);

        // the first ones also make the default location: there is one afterwards
        await Task.WhenAll(Enumerable.Range(1, 20).Select(i => Task.Run(() => app.BookAsync(admin, item.Id, i, 10m))));

        var level = await app.LevelAsync(admin, item.Id);
        Assert.Equal((210m, 10m), (level.OnHand, level.AverageCost));
        var balances = await app.DbAsync(company.Id, db => db.StockMovement.AsNoTracking().Where(m => m.ItemId == item.Id).OrderBy(m => m.Id).Select(m => new { m.Quantity, m.Balance }).ToListAsync());
        Assert.Equal(20, balances.Count);
        Assert.Equal(210m, balances.Max(b => b.Balance));
        Assert.Equal(20, balances.Select(b => b.Balance).Distinct().Count());
        Assert.Equal(1, await app.DbAsync(company.Id, db => db.Location.CountAsync()));

        // by hand never below zero, also when everybody wants the last ones at once
        var taken = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(async () =>
        {
            try
            {
                await app.BookAsync(admin, item.Id, -50m);
                return true;
            }
            catch (Contracts.BizException ex) when (ex.Code == "below_zero")
            {
                return false;
            }
        })));
        Assert.Equal(4, taken.Count(t => t));
        Assert.Equal(10m, (await app.LevelAsync(admin, item.Id)).OnHand);
    }

    [DatabaseFact]
    public async Task Bookings_of_the_same_items_in_opposite_order_never_wait_for_each_other()
    {
        var (company, admin) = await app.CompanyAsync("Reihenfolge");
        var (main, north) = await app.TwoLocationsAsync(admin);
        var a = await app.ItemAsync(admin, "A");
        var b = await app.ItemAsync(admin, "B");
        await app.BookAsync(admin, a.Id, 100m, location: main.Id);
        await app.BookAsync(admin, a.Id, 100m, location: north.Id);
        StockBookingLine[] lines =
        [
            new(a.Id, 1m) { LocationId = main.Id }, new(b.Id, 1m) { LocationId = north.Id }, new(a.Id, 1m) { LocationId = north.Id }, new(b.Id, 1m) { LocationId = main.Id },
        ];
        Task Book(int i) => app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<IStockBooking>()
            .BookAsync(new StockSource("test.move", Guid.NewGuid(), "T-" + i), "1", i % 2 == 0 ? lines : [.. lines.Reverse()]));
        Task Move(int i) => app.StockAsync(admin, s => s.TransferAsync(new TransferInput
        {
            ItemId = a.Id, FromLocationId = i % 2 == 0 ? main.Id : north.Id, ToLocationId = i % 2 == 0 ? north.Id : main.Id, Quantity = 1m,
        }));

        // a deadlock would fail one of them (40P01)
        await Task.WhenAll(Enumerable.Range(0, 24).Select(i => Task.Run(() => i % 3 == 0 ? Move(i) : Book(i)))).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(200m + (2 * 16), (await app.LevelAsync(admin, a.Id)).OnHand);
        Assert.Equal(2m * 16, (await app.LevelAsync(admin, b.Id)).OnHand);
    }

    [DatabaseFact]
    public async Task A_booking_with_the_same_source_and_key_books_once()
    {
        var (company, admin) = await app.CompanyAsync("Schluessel");
        var item = await app.ItemAsync(admin);
        var source = new StockSource("purchasing.order", Guid.NewGuid(), "BE-0007");
        Task<StockBookingResult> Book(StockSource from, string key) => app.AsAsync(TestActors.System(company.Id), sp =>
            sp.GetRequiredService<IStockBooking>().BookAsync(from, key, [new StockBookingLine(item.Id, 5m, 3m), new StockBookingLine(item.Id, 2m, 3m)]));

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Book(source, "receipt-1"))));
        Assert.Equal(1, results.Count(r => r.Booked));
        Assert.Equal(2, results.Single(r => r.Booked).MovementIds.Count);
        Assert.Equal(7m, (await app.LevelAsync(admin, item.Id)).OnHand);

        // another key or another document is another booking
        Assert.True((await Book(source, "receipt-2")).Booked);
        Assert.True((await Book(source with { ReferenceId = Guid.NewGuid() }, "receipt-1")).Booked);
        Assert.Equal(21m, (await app.LevelAsync(admin, item.Id)).OnHand);
    }

    [DatabaseFact]
    public async Task An_event_two_workers_deliver_at_once_books_once()
    {
        var (company, admin) = await app.CompanyAsync("Zwei Arbeiter");
        await app.IssueOnOrderAsync(company.Id);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 50m);
        for (var round = 0; round < 3; round++)
        {
            var order = await app.ActAsync(admin, await app.OrderAsync(admin, (item, 4m), (item, 1m)), OrderActions.Confirm);
            await app.DispatchAsync();
            Assert.Equal(5m, (await app.LevelAsync(admin, item.Id)).Reserved);
            await app.ActAsync(admin, order, OrderActions.Complete);
            var completed = await app.EnvelopeAsync(company, SalesEvents.OrderCompleted, order.Id);
            await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => app.DeliverAsync(company, completed))));
            await app.DispatchAsync();
            var level = await app.LevelAsync(admin, item.Id);
            Assert.Equal((50m - (5m * (round + 1)), 0m), (level.OnHand, level.Reserved));
            Assert.Equal(2, await app.DbAsync(company.Id, db => db.StockMovement.CountAsync(m => m.EventId == completed.Id)));
        }
    }

    [DatabaseFact]
    public async Task An_item_counted_from_now_on_while_its_order_is_confirmed_is_held_by_it()
    {
        var (company, admin) = await app.CompanyAsync("Umgeschaltet");
        for (var round = 0; round < 10; round++)
        {
            var item = await app.ItemAsync(admin, "Kabel " + round, tracks: false);
            var order = await app.ActAsync(admin, await app.OrderAsync(admin, (item, 5m)), OrderActions.Confirm);
            var confirmed = await app.EnvelopeAsync(company, SalesEvents.OrderConfirmed, order.Id);

            // two workers: whichever looks first, the other one sees what it did
            await Task.WhenAll(
                Task.Run(() => app.DeliverAsync(company, confirmed)),
                Task.Run(async () =>
                {
                    await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().UpdateAsync(item.Id, new ItemInput { Name = item.Name, SalesPrice = 1m, TracksStock = true }, null));
                    await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<OrderStock>().FollowAsync(item.Id, CancellationToken.None));
                })).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(5m, (await app.LevelAsync(admin, item.Id)).Reserved);
        }
    }
}
