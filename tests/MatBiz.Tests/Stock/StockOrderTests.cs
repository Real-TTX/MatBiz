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
        var (_, admin) = await app.CompanyAsync("Unter null");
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
    public async Task The_reservation_stays_at_the_location_it_was_made_and_the_goods_leave_from_there()
    {
        var (company, admin) = await app.CompanyAsync("Ort");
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
