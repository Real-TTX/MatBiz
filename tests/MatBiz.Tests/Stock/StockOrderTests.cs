using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Items.Business;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Modules;
using MatBiz.Stock;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Stock;

/// <summary>What orders hold and take out (W-01): once per event, whatever order the events come in, and again after the module was off.</summary>
[Collection(StockCollection.Name)]
public sealed class StockOrderTests(StockFactory app)
{
    [DatabaseFact]
    public async Task An_event_delivered_twice_books_once()
    {
        var (company, admin) = await app.CompanyAsync("Doppelt");
        await app.IssueOnOrderAsync(company.Id);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 3m);
        var order = await app.ConfirmedAsync(admin, (item, 2m));
        var confirmed = await app.EnvelopeAsync(company, SalesEvents.OrderConfirmed, order.Id);
        await app.DeliverAsync(company, confirmed);
        await app.DeliverAsync(company, confirmed);
        Assert.Equal((3m, 2m), await FiguresAsync(admin, item.Id));

        await app.ActAsync(admin, order, OrderActions.Complete);
        var completed = await app.EnvelopeAsync(company, SalesEvents.OrderCompleted, order.Id);
        await app.DispatchAsync();
        await app.DeliverAsync(company, completed);
        await app.DeliverAsync(company, completed);
        Assert.Equal((1m, 0m), await FiguresAsync(admin, item.Id));

        // the confirmation comes once more after the completion: the order holds nothing any more
        await app.DeliverAsync(company, confirmed);
        Assert.Equal((1m, 0m), await FiguresAsync(admin, item.Id));
    }

    [DatabaseFact]
    public async Task The_latest_shows_movements_however_much_an_order_holds()
    {
        var (_, admin) = await app.CompanyAsync("Neuestes");
        var items = new List<ItemDto>();
        for (var i = 0; i < 6; i++)
        {
            items.Add(await app.ItemAsync(admin, "Teil " + i));
        }

        // without a movement the order has every place
        await app.ConfirmedAsync(admin, [.. items.Select(i => (i, 1m))]);
        Assert.Equal((0, 4), await LatestAsync());

        // one movement has its place, the order the others
        await app.BookAsync(admin, items[0].Id, 5m);
        Assert.Equal((1, 3), await LatestAsync());

        // enough movements, and an order that is newer than all of them: half each
        await app.BookAsync(admin, items[1].Id, 5m);
        await app.BookAsync(admin, items[2].Id, 5m);
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await app.ConfirmedAsync(admin, [.. items.Select(i => (i, 1m))]);
        Assert.Equal((2, 2), await LatestAsync());

        async Task<(int Movements, int Held)> LatestAsync()
        {
            var latest = await app.StockAsync(admin, s => s.LatestAsync(4));
            return (latest.Count(n => n.Movement is not null), latest.Count(n => n.Reservation is not null));
        }
    }

    [DatabaseFact]
    public async Task A_cancelled_order_lets_go_of_its_goods()
    {
        var (company, admin) = await app.CompanyAsync("Storno");
        var item = await app.ItemAsync(admin);
        var order = await app.ConfirmedAsync(admin, (item, 2m), (item, 3m));

        // more than there is: a shortage, not an error
        var level = await app.LevelAsync(admin, item.Id);
        Assert.Equal((0m, 5m, -5m), (level.OnHand, level.Reserved, level.Available));
        await app.ActAsync(admin, order, OrderActions.Cancel, "Kunde sagt ab");
        await app.DispatchAsync();
        Assert.Equal((0m, 0m), await FiguresAsync(admin, item.Id));
        Assert.Equal(0, await app.DbAsync(company.Id, db => db.StockReservation.CountAsync()));
        Assert.Equal(0, await app.DbAsync(company.Id, db => db.StockMovement.CountAsync()));
    }

    [DatabaseFact]
    public async Task A_completed_order_may_take_a_location_below_zero()
    {
        var (company, admin) = await app.CompanyAsync("Unter null");
        await app.IssueOnOrderAsync(company.Id);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 1m);
        await app.ActAsync(admin, await app.ConfirmedAsync(admin, (item, 4m)), OrderActions.Complete);
        await app.DispatchAsync();
        Assert.Equal((-3m, 0m), await FiguresAsync(admin, item.Id));
        await StockFactory.RefusedAsync("below_zero", () => app.BookAsync(admin, item.Id, -1m));
        Assert.Equal(-2m, (await app.BookAsync(admin, item.Id, 1m)).Balance);
    }

    [DatabaseFact]
    public async Task Without_the_setting_orders_book_nothing()
    {
        var (company, admin) = await app.CompanyAsync("Ohne Auftraege");
        await app.IssueOnOrderAsync(company.Id);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 5m);
        await app.SetAsync(company.Id, (StockModule.BookSales, "false"));
        var order = await app.ConfirmedAsync(admin, (item, 2m));
        Assert.Equal((5m, 0m), await FiguresAsync(admin, item.Id));
        await app.ActAsync(admin, order, OrderActions.Complete);
        await app.DispatchAsync();
        Assert.Equal((5m, 0m), await FiguresAsync(admin, item.Id));
    }

    [DatabaseFact]
    public async Task Switched_off_it_answers_nothing_and_back_on_the_reservations_of_open_orders_are_there()
    {
        var (company, admin) = await app.CompanyAsync("Aus und an");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m);
        var gone = await app.ConfirmedAsync(admin, (item, 1m));
        var done = await app.ConfirmedAsync(admin, (item, 2m));
        var client = app.ClientAs(admin);
        Assert.Contains("href=\"/stock\"", await client.TextAsync("/items"), StringComparison.Ordinal);

        await app.SwitchOffAsync(admin, ModuleIds.Stock);
        Assert.DoesNotContain("href=\"/stock\"", await client.TextAsync("/items"), StringComparison.Ordinal);
        foreach (var path in new[] { "/stock", "/stock/Book", "/stock/Item?id=" + item.Id, StockFactory.Api + "summary", StockFactory.Api + "levels/" + item.Id })
        {
            using var answer = await client.GetAsync(new Uri(path, UriKind.Relative));
            Assert.Equal(System.Net.HttpStatusCode.NotFound, answer.StatusCode);
        }

        Assert.False(await app.AsAsync(admin, sp => Task.FromResult(sp.GetRequiredService<IStockReader>().Available)));
        Assert.False(await app.AsAsync(admin, sp => Task.FromResult(sp.GetRequiredService<IStockBooking>().Available)));
        Assert.Null(await app.AsAsync(admin, sp => sp.GetRequiredService<IStockReader>().LevelAsync(item.Id)));

        // while it is off: one order is cancelled, one completed, one confirmed, one stays open; nobody tells the stock
        await app.ActAsync(admin, gone, OrderActions.Cancel, "weg");
        await app.ActAsync(admin, done, OrderActions.Complete);
        await app.ConfirmedAsync(admin, (item, 4m));
        await app.OrderAsync(admin, (item, 8m));
        await app.DispatchAsync();

        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Stock, withRequirements: false));
        Assert.True(await app.AsAsync(admin, sp => Task.FromResult(sp.GetRequiredService<IStockReader>().Available)));
        Assert.Equal((10m, 4m), await FiguresAsync(admin, item.Id));
        Assert.Equal(1, await app.DbAsync(company.Id, db => db.StockReservation.CountAsync()));
    }

    [DatabaseFact]
    public async Task Goods_counted_from_now_on_are_held_by_the_orders_that_are_confirmed_already()
    {
        var (company, admin) = await app.CompanyAsync("Spaeter gefuehrt");
        var item = await app.ItemAsync(admin, "Kabel", tracks: false);
        var other = await app.ItemAsync(admin, "Stecker", tracks: false);
        await app.ConfirmedAsync(admin, (item, 5m), (other, 3m));
        Assert.Equal(0, await Held());
        await Track(item, true);
        await app.DispatchAsync();
        await app.BookAsync(admin, item.Id, 5m);
        var level = await app.LevelAsync(admin, item.Id);
        Assert.Equal((5m, 5m, 0m), (level.OnHand, level.Reserved, level.Available));

        // booked before anybody told the stock that it counts
        await Track(other, true);
        await app.BookAsync(admin, other.Id, 5m);
        await app.DispatchAsync();
        Assert.Equal((5m, 3m), await FiguresAsync(admin, other.Id));

        // no longer counted: nothing is held; confirmed meanwhile and counted again, both orders hold
        await Track(item, false);
        await app.DispatchAsync();
        Assert.Equal((0, 1), (await Held(item), await Held()));
        await app.ConfirmedAsync(admin, (item, 2m));
        await Track(item, true);
        await app.DispatchAsync();
        Assert.Equal((5m, 7m), await FiguresAsync(admin, item.Id));

        // switched off, on again and an order confirmed in between, before one of the events was delivered
        await Track(item, false);
        await app.ActAsync(admin, await app.OrderAsync(admin, (item, 1m)), OrderActions.Confirm);
        await Track(item, true);
        await app.DispatchAsync();
        Assert.Equal((5m, 8m), await FiguresAsync(admin, item.Id));

        // no longer counted while the module was off: it hears of it when it comes back, and of the next change too
        await app.SwitchOffAsync(admin, ModuleIds.Stock);
        await Track(item, false);
        await app.DispatchAsync();
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Stock, withRequirements: false));
        Assert.Equal(0, await Held(item));
        await Track(item, true);
        await app.DispatchAsync();
        Assert.Equal((5m, 8m), await FiguresAsync(admin, item.Id));

        // another change of the item, delivered once more, changes nothing
        await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().UpdateAsync(item.Id, new ItemInput { Name = "Kabel lang", SalesPrice = 1m, TracksStock = true }, null));
        await app.DispatchAsync();
        Assert.Equal((5m, 8m), await FiguresAsync(admin, item.Id));

        Task Track(ItemDto which, bool tracks) =>
            app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().UpdateAsync(which.Id, new ItemInput { Name = which.Name, SalesPrice = which.SalesPrice, TracksStock = tracks }, null));
        Task<int> Held(ItemDto? of = null) => app.DbAsync(company.Id, db => db.StockReservation.CountAsync(r => of == null || r.ItemId == of.Id));
    }

    [DatabaseFact]
    public async Task Sales_switched_on_after_the_stock_makes_the_reservations_what_the_orders_say()
    {
        var (company, admin) = await app.CompanyAsync("Verkauf zuletzt");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m);
        var done = await app.ConfirmedAsync(admin, (item, 5m));
        await app.SwitchOffAsync(admin, ModuleIds.Stock);
        await app.ActAsync(admin, done, OrderActions.Complete);
        var open = await app.ConfirmedAsync(admin, (item, 2m));
        await app.SwitchOffAsync(admin, ModuleIds.Sales);
        foreach (var module in new[] { ModuleIds.Stock, ModuleIds.Sales })
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(module, withRequirements: false));
        }

        await app.DispatchAsync();
        Assert.Equal((10m, 2m), await FiguresAsync(admin, item.Id));
        Assert.Equal(open.Id, Assert.Single(await app.DbAsync(company.Id, db => db.StockReservation.AsNoTracking().ToListAsync())).OrderId);
    }

    [DatabaseFact]
    public async Task The_reservation_stays_at_the_location_it_was_made_and_the_goods_leave_from_there()
    {
        var (company, admin) = await app.CompanyAsync("Ort");
        await app.IssueOnOrderAsync(company.Id);
        var (main, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 5m, location: main.Id);
        await app.BookAsync(admin, item.Id, 5m, location: north.Id);
        var order = await app.ConfirmedAsync(admin, (item, 2m));
        await app.LocationsAsync(admin, l => l.SaveAsync(new LocationInput { Id = north.Id, Code = north.Code, Name = north.Name, IsDefault = true }));

        // the event once more changes nothing: the goods are held where they were
        await app.DeliverAsync(company, await app.EnvelopeAsync(company, SalesEvents.OrderConfirmed, order.Id));
        Assert.Equal(main.Id, Assert.Single((await app.StockAsync(admin, s => s.ReservationsAsync(ListRequest.Default))).Items).LocationId);
        await app.ActAsync(admin, order, OrderActions.Complete);
        await app.DispatchAsync();
        var level = await app.LevelAsync(admin, item.Id);
        Assert.Equal([("NORD", 5m), ("HL", 3m)], level.Locations.Select(l => (l.Code, l.OnHand)));
    }

    [DatabaseFact]
    public async Task The_demo_data_comes_also_when_the_running_app_booked_an_order_first()
    {
        // as beside a running app: it hears of the completed order before the seeder of the stock had its turn
        var (company, admin) = await app.CompanyAsync("Demo");
        await app.IssueOnOrderAsync(company.Id);
        var item = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Number = "A-00142", Name = "Kabel", SalesPrice = 10m }));
        await app.ActAsync(admin, await app.ConfirmedAsync(admin, (item, 2m)), OrderActions.Complete);
        await app.DispatchAsync();
        Assert.Equal((-2m, 0m), await FiguresAsync(admin, item.Id));

        var context = new DemoContext(DateOnly.FromDateTime(app.Clock.GetUtcNow().UtcDateTime)) { CompanyId = company.Id };
        for (var turn = 0; turn < 2; turn++)
        {
            await app.AsAsync(TestActors.System(company.Id), sp => sp.GetServices<IDemoData>().Single(d => d.Key == "stock").SeedAsync(context, CancellationToken.None));
            Assert.Equal((46m, 0m), await FiguresAsync(admin, item.Id));
        }

        var places = await app.LocationsAsync(admin, l => l.ListAsync());
        Assert.Equal(["HL", "AL", "WS"], places.Select(l => l.Code));
        Assert.NotNull(places[0].Address);
    }

    private async Task<(decimal OnHand, decimal Reserved)> FiguresAsync(Kernel.Hosting.BizActor actor, Guid item)
    {
        var level = await app.LevelAsync(actor, item);
        return (level.OnHand, level.Reserved);
    }
}
