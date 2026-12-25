using MatBiz.Contracts;
using MatBiz.Contracts.Production;
using MatBiz.Domain.Production;
using MatBiz.Production;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static MatBiz.Tests.Sales.DeliveryKit;

namespace MatBiz.Tests.Production;

/// <summary>Bills of materials, orders and what they do to the stock (E-08, ported from generation 2).</summary>
[Collection(ProductionCollection.Name)]
public sealed class ProductionTests(ProductionFactory app)
{
    [DatabaseFact]
    public async Task An_order_consumes_components_and_makes_the_article()
    {
        var (_, admin) = await app.CompanyAsync();
        var bench = await app.ItemAsync(admin, "Bank");
        var leg = await app.ItemAsync(admin, "Bein", 19m, 4m);
        var plate = await app.ItemAsync(admin, "Platte", 31m, 10m);
        Assert.Equal("bom_missing", await CodeAsync(() => app.PlannedAsync(admin, bench, 1m)));
        Assert.Equal("not_goods", await CodeAsync(async () => await app.BomAsync(admin, bench, (await app.ServiceAsync(admin), 1m))));
        Assert.Equal("bom_circle", await CodeAsync(() => app.BomAsync(admin, bench, (bench, 1m))));

        var bom = await app.BomAsync(admin, bench, (leg, 4m), (plate, 1m));
        Assert.Equal((2, 26m), (bom.Components, bom.UnitCost));
        Assert.Equal("quantity", await CodeAsync(() => app.PlannedAsync(admin, bench, 0m)));
        var order = await app.PlannedAsync(admin, bench, 3m);
        Assert.Equal(("FA-00001", ProductionStatus.Planned), (order.Number, order.Status));
        Assert.Equal([12m, 3m], order.Components.Select(c => c.Quantity));
        Assert.Equal("not_started", await CodeAsync(() => app.CompleteAsync(admin, order)));
        await app.OrdersAsync(admin, o => o.StartAsync(order.Id, order.Revision));
        Assert.Equal("reason_required", await CodeAsync(() => app.OrdersAsync(admin, o => o.CancelAsync(order.Id, " "))));

        var done = await app.CompleteAsync(admin, order);
        Assert.Equal((ProductionStatus.Completed, 3m, 26m), (done.Status, done.CompletedQuantity, done.UnitCost));
        Assert.True(Assert.Single(done.Outputs).IsBooked);
        Assert.Equal("not_started", await CodeAsync(() => app.CompleteAsync(admin, order)));
        Assert.Equal((3m, 7m, 28m), ((await app.LevelAsync(admin, bench)).OnHand, (await app.LevelAsync(admin, leg)).OnHand, (await app.LevelAsync(admin, plate)).OnHand));
        Assert.Equal(26m, (await app.LevelAsync(admin, bench)).AverageCost);
        Assert.Equal("not_open", await CodeAsync(() => app.OrdersAsync(admin, o => o.CancelAsync(order.Id, "zu spaet"))));
    }

    [DatabaseFact]
    public async Task A_completion_delivered_twice_books_once_even_after_a_crash_in_between()
    {
        var (company, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 4m));
        var order = await app.CompleteAsync(admin, await app.StartedAsync(admin, made, 2m));
        await app.DispatchAsync();

        // the stock booked, and the process died before it was written down; the average is another one in the meantime
        await app.BookAsync(admin, part, 8m, 9m);
        await app.DbAsync(admin, db => db.ProductionOutput.Where(o => o.Order!.AppId == order.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.BookedDate, (DateTime?)null)));
        Assert.False(Assert.Single((await app.NowAsync(admin, order)).Outputs).IsBooked);
        await app.CatchUpAsync(company);
        await app.SyncAsync(company, order);
        Assert.True(Assert.Single((await app.NowAsync(admin, order)).Outputs).IsBooked);
        Assert.Equal([-8m], await app.MovementsAsync(admin, part));
        Assert.Equal([2m], await app.MovementsAsync(admin, made));
        Assert.Equal((2m, 8m), ((await app.LevelAsync(admin, made)).OnHand, (await app.LevelAsync(admin, made)).AverageCost));
    }

    [DatabaseFact]
    public async Task Two_people_and_a_double_click_report_the_same_pieces_once()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 40m, 2m));
        await app.BomAsync(admin, made, (part, 4m));
        var clicked = await app.StartedAsync(admin, made, 5m);
        var key = Guid.CreateVersion7();
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => app.OrdersAsync(admin, o =>
            o.CompleteAsync(clicked.Id, new CompleteInput { RequestId = key, Quantity = 2m, IsFinal = false }, clicked.Revision))));
        Assert.All(answers, a => Assert.Equal(2m, a.CompletedQuantity));
        Assert.Equal((2m, 32m), ((await app.LevelAsync(admin, made)).OnHand, (await app.LevelAsync(admin, part)).OnHand));

        // two people who saw the same order: one of them hears that it changed
        var seen = (await app.NowAsync(admin, clicked)).Revision;
        var both = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try
            {
                await app.OrdersAsync(admin, o => o.CompleteAsync(clicked.Id, new CompleteInput { RequestId = Guid.CreateVersion7(), Quantity = 1m, IsFinal = false }, seen));
                return true;
            }
            catch (BizConflictException)
            {
                return false;
            }
        }));
        Assert.Single(both, done => done);
        await app.DispatchAsync();
        Assert.Equal((3m, 28m), ((await app.LevelAsync(admin, made)).OnHand, (await app.LevelAsync(admin, part)).OnHand));
        var id = Guid.CreateVersion7();
        var twice = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => app.OrdersAsync(admin, o => o.CreateAsync(new ProductionOrderInput { Id = id, ItemId = made.Id, Quantity = 1m }))));
        Assert.Single(twice.Select(o => o.Number).Distinct());
    }

    [DatabaseFact]
    public async Task Parts_take_their_share_and_come_back_with_a_reason()
    {
        var (company, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Leim", 20m, 3m));
        await app.BomAsync(admin, made, (part, 0.333m));
        var order = await app.StartedAsync(admin, made, 10m);
        order = await app.CompleteAsync(admin, order, new CompleteInput { Quantity = 4m, IsFinal = false });
        Assert.Equal((ProductionStatus.Started, 4m, 1.332m), (order.Status, order.CompletedQuantity, order.Components[0].ConsumedQuantity));
        Assert.Equal(1.998m, (await app.LevelAsync(admin, part)).Reserved);
        order = await app.CompleteAsync(admin, order, new CompleteInput { Quantity = 6m, IsFinal = false });
        Assert.Equal((ProductionStatus.Completed, 3.33m), (order.Status, order.Components[0].ConsumedQuantity));
        Assert.Equal((16.67m, 0m, 10m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, part)).Reserved, (await app.LevelAsync(admin, made)).OnHand));

        var first = order.Outputs[0];
        Assert.Equal("reason_required", await CodeAsync(() => app.OrdersAsync(admin, o => o.ReverseAsync(order.Id, first.Id, null))));
        var back = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => app.OrdersAsync(admin, o => o.ReverseAsync(order.Id, first.Id, "falsch gezaehlt", order.Revision))));
        Assert.All(back, o => Assert.Equal((ProductionStatus.Started, 6m), (o.Status, o.CompletedQuantity)));
        await app.DispatchAsync();
        await app.CatchUpAsync(company);
        Assert.Equal((18.002m, 1.332m, 6m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, part)).Reserved, (await app.LevelAsync(admin, made)).OnHand));
        Assert.Equal((3m, 0.999m), ((await app.LevelAsync(admin, part)).AverageCost, (await app.LevelAsync(admin, made)).AverageCost));

        // an order with pieces that stand is not given up, but ended
        Assert.Equal("has_outputs", await CodeAsync(() => app.OrdersAsync(admin, o => o.CancelAsync(order.Id, "x"))));
        Assert.Equal(ProductionStatus.Completed, (await app.OrdersAsync(admin, o => o.CloseAsync(order.Id))).Status);
        Assert.Equal(0m, (await app.LevelAsync(admin, part)).Reserved);
    }

    [DatabaseFact]
    public async Task An_output_that_is_taken_back_before_it_was_booked_leaves_nothing()
    {
        var (company, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        var order = await app.CompleteAsync(admin, await app.StartedAsync(admin, made, 2m));

        // as if neither the booking nor the reversal was written down
        await app.OrdersAsync(admin, o => o.ReverseAsync(order.Id, order.Outputs[0].Id, "x"));
        await app.DbAsync(admin, db => db.ProductionOutput.Where(o => o.Order!.AppId == order.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.BookedDate, (DateTime?)null).SetProperty(o => o.ReversalBookedDate, (DateTime?)null)));
        await app.SyncAsync(company, order);
        await app.SyncAsync(company, order);
        Assert.Equal((0m, 10m), ((await app.LevelAsync(admin, made)).OnHand, (await app.LevelAsync(admin, part)).OnHand));
        Assert.Equal([-2m, 2m], (await app.MovementsAsync(admin, part)).Order());
    }

    [DatabaseFact]
    public async Task Actual_quantities_are_what_gets_booked_and_held()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 20m, 5m));
        var glue = await app.ItemAsync(admin, "Leim", 5m, 1m);
        await app.BomAsync(admin, made, (part, 4m), (glue, 1m));
        var planned = await app.PlannedAsync(admin, made, 2m);
        Assert.Equal(8m, (await app.LevelAsync(admin, part)).Reserved);
        Assert.Equal("not_started", await CodeAsync(() => app.OrdersAsync(admin, o => o.SetActualAsync(planned.Id, part.Id, 9m))));
        await app.OrdersAsync(admin, o => o.StartAsync(planned.Id));
        await app.OrdersAsync(admin, o => o.SetActualAsync(planned.Id, part.Id, 9m));
        await app.OrdersAsync(admin, o => o.SetActualAsync(planned.Id, glue.Id, 0m));
        Assert.Equal((9m, 0m), ((await app.LevelAsync(admin, part)).Reserved, (await app.LevelAsync(admin, glue)).Reserved));

        // one piece less than ordered, and the order is done with it: everything it took is in that piece
        var done = await app.CompleteAsync(admin, planned, new CompleteInput { Quantity = 1m });
        Assert.Equal((ProductionStatus.Completed, 1m, 45m), (done.Status, done.CompletedQuantity, done.UnitCost));
        Assert.Equal((11m, 5m, 1m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, glue)).OnHand, (await app.LevelAsync(admin, made)).OnHand));
        Assert.Empty(await app.MovementsAsync(admin, glue));
    }

    [DatabaseFact]
    public async Task Open_orders_hold_their_components_beside_the_orders_of_customers()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 5m));
        await app.BomAsync(admin, made, (part, 4m));
        var first = await app.PlannedAsync(admin, made, 2m);
        var second = await app.PlannedAsync(admin, made, 1m);
        Assert.Equal((12m, -2m), ((await app.LevelAsync(admin, part)).Reserved, (await app.LevelAsync(admin, part)).Available));
        var shown = await app.NowAsync(admin, second);
        Assert.Equal((2m, true), (shown.Components[0].Available, shown.Components[0].IsShort));
        await app.OrdersAsync(admin, o => o.UpdateAsync(first.Id, new ProductionOrderInput { Quantity = 1m }, first.Revision));
        Assert.Equal(8m, (await app.LevelAsync(admin, part)).Reserved);
        Assert.False((await app.NowAsync(admin, second)).Components[0].IsShort);
        await app.OrdersAsync(admin, o => o.CancelAsync(first.Id, "nicht mehr noetig"));
        Assert.Equal(4m, (await app.LevelAsync(admin, part)).Reserved);
        await app.SetAsync(admin, ProductionModule.BookStock, on: false);
        await app.CompleteAsync(admin, await app.OrdersAsync(admin, o => o.StartAsync(second.Id)));
        Assert.Equal((0m, 10m, 0m), ((await app.LevelAsync(admin, part)).Reserved, (await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, made)).OnHand));
    }

    [DatabaseFact]
    public async Task With_require_components_a_missing_part_stops_the_completion()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 5m, 2m));
        await app.BomAsync(admin, made, (part, 4m));
        await app.SetAsync(admin, ProductionModule.RequireComponents, on: true);
        var (one, two) = (await app.StartedAsync(admin, made, 1m), await app.StartedAsync(admin, made, 1m));

        // two orders want the last parts at once: one gets them
        var codes = await Task.WhenAll(new[] { one, two }.Select(async o =>
        {
            try
            {
                await app.CompleteAsync(admin, o);
                return "ok";
            }
            catch (BizException ex)
            {
                return ex.Code;
            }
        }));
        Assert.Equal(["component_missing", "ok"], codes.Order());
        Assert.Equal((1m, 1m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, made)).OnHand));

        // without the setting it goes below zero, as the stock does everywhere
        await app.SetAsync(admin, ProductionModule.RequireComponents, on: false);
        var left = codes[0] == "ok" ? two : one;
        await app.CompleteAsync(admin, left);
        Assert.Equal(-3m, (await app.LevelAsync(admin, part)).OnHand);
    }

    [DatabaseFact]
    public async Task A_changed_bill_leaves_open_orders_alone_until_somebody_takes_it_over()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 20m, 5m));
        var screw = await app.ItemAsync(admin, "Schraube", 100m, 1m);
        var bom = await app.BomAsync(admin, made, (part, 4m));
        var (kept, taken) = (await app.PlannedAsync(admin, made, 2m), await app.PlannedAsync(admin, made, 1m));
        Assert.False(kept.BomChanged);
        await app.BomsAsync(admin, b => b.SaveAsync(made.Id, new BomInput { Lines = [new BomLineInput(part.Id, 3m), new BomLineInput(screw.Id, 8m)] }, bom.Revision));
        await Assert.ThrowsAsync<BizConflictException>(() => app.BomsAsync(admin, b => b.RemoveLineAsync(made.Id, screw.Id, bom.Revision)));

        kept = await app.NowAsync(admin, kept);
        Assert.True(kept.BomChanged);
        Assert.Equal(8m, Assert.Single(kept.Components).Quantity);
        taken = await app.OrdersAsync(admin, o => o.RefreshBomAsync(taken.Id));
        Assert.False(taken.BomChanged);
        Assert.Equal([3m, 8m], taken.Components.Select(c => c.Quantity));
        Assert.Equal((11m, 8m), ((await app.LevelAsync(admin, part)).Reserved, (await app.LevelAsync(admin, screw)).Reserved));

        // the bill is gone; what was ordered is made
        await app.BomsAsync(admin, async b =>
        {
            await b.DeleteAsync(made.Id);
            return 0;
        });
        await app.OrdersAsync(admin, o => o.StartAsync(kept.Id));
        Assert.Equal(ProductionStatus.Completed, (await app.CompleteAsync(admin, kept)).Status);
        Assert.Equal(12m, (await app.LevelAsync(admin, part)).OnHand);
    }

    [DatabaseFact]
    public async Task Two_bills_saved_at_once_never_make_a_circle()
    {
        var (_, admin) = await app.CompanyAsync();
        var (a, b, c) = (await app.ItemAsync(admin, "A"), await app.ItemAsync(admin, "B"), await app.ItemAsync(admin, "C"));
        await app.BomAsync(admin, a, (b, 1m));
        var codes = await Task.WhenAll(new[] { (b, c), (c, a) }.Select(async pair =>
        {
            try
            {
                await app.BomAsync(admin, pair.Item1, (pair.Item2, 1m));
                return "ok";
            }
            catch (BizException ex)
            {
                return ex.Code;
            }
        }));
        Assert.Equal(["bom_circle", "ok"], codes.Order());
        Assert.Equal(a.Id, Assert.Single(await app.BomsAsync(admin, s => s.WhereUsedAsync(b.Id))).ItemId);
        Assert.Equal(BomRules.MaxQuantity, (await app.BomAsync(admin, a, (b, BomRules.MaxQuantity))).Lines[0].Quantity);
    }
}
