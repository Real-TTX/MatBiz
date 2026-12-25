using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Production;
using MatBiz.Items.Business;
using MatBiz.Kernel.Hosting;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Production.Models;
using MatBiz.Stock.Business;
using MatBiz.Stock.Data;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Sales.DeliveryKit;
using static MatBiz.Tests.Tracking.TrackingFactory;

namespace MatBiz.Tests.Production;

/// <summary>What goes wrong around an order (E-08): more pieces than ordered, scrap, articles that are gone, quantities nobody can book, others at the same moment.</summary>
[Collection(ProductionCollection.Name)]
public sealed class ProductionEdgeTests(ProductionFactory app)
{
    [DatabaseFact]
    public async Task Components_come_back_with_the_cost_they_left_with()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 4m));
        var order = await app.CompleteAsync(admin, await app.StartedAsync(admin, made, 2m));
        await app.BookAsync(admin, part, 8m, 9m);
        Assert.Equal(7.6m, (await app.LevelAsync(admin, part)).AverageCost);

        // 2 at 2 and 8 at 9 lie there; 8 at 2 come back
        await app.OrdersAsync(admin, o => o.ReverseAsync(order.Id, order.Outputs[0].Id, "falsch gezaehlt"));
        Assert.Equal((18m, 5.111111m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, part)).AverageCost));
    }

    [DatabaseFact]
    public async Task More_pieces_than_ordered_take_more_and_the_page_says_so_first()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 40m, 2m));
        var glue = await app.ItemAsync(admin, "Leim", 10m, 1m);
        await app.BomAsync(admin, made, (part, 4m), (glue, 1m));
        var order = await app.StartedAsync(admin, made, 2m);

        // the glue was set by hand: that is what the order takes, whatever it makes
        await app.OrdersAsync(admin, o => o.SetActualAsync(order.Id, glue.Id, 1.5m));
        Assert.Equal([12m, 1.5m], (await app.OrdersAsync(admin, o => o.CompletionAsync(order.Id, 3m, isFinal: false))).Parts.Select(p => p.Take));

        using var client = app.ClientAs(admin);
        var page = $"/production/Complete?id={order.Id}";
        var html = await client.AssertPageAsync(page);
        Assert.Contains($"data-take=\"{part.Id}\"", html, StringComparison.Ordinal);
        var fields = new Dictionary<string, string> { ["Id"] = order.Id.ToString(), ["Key"] = Guid.CreateVersion7().ToString(), ["Quantity"] = "3", ["IsFinal"] = "false", ["Shown"] = "2" };
        using (var first = await client.PostFormAsync(page, fields))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Contains("data-production-look=\"more\"", await first.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Empty((await app.NowAsync(admin, order)).Outputs);
        fields["Shown"] = "3";
        using (var second = await client.PostFormAsync(page, fields))
        {
            Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        }

        var done = await app.NowAsync(admin, order);
        Assert.Equal((ProductionStatus.Completed, 3m, 8.5m), (done.Status, done.CompletedQuantity, done.UnitCost));
        Assert.Equal((28m, 8.5m, 3m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, glue)).OnHand, (await app.LevelAsync(admin, made)).OnHand));
    }

    [DatabaseFact]
    public async Task What_was_used_up_without_a_piece_leaves_the_stock_with_its_cost()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 20m, 5m));
        await app.BomAsync(admin, made, (part, 4m));
        var order = await app.CompleteAsync(admin, await app.StartedAsync(admin, made, 3m), new CompleteInput { Quantity = 2m, IsFinal = false });
        Assert.Equal("quantity", await CodeAsync(() => app.CompleteAsync(admin, order, new CompleteInput { Quantity = 0m, IsFinal = false })));

        using var client = app.ClientAs(admin);
        var page = $"/production/Close?id={order.Id}";
        Assert.Contains(part.Name, await client.AssertPageAsync(page), StringComparison.Ordinal);
        using (var closed = await client.PostFormAsync(page, new Dictionary<string, string>
               {
                   ["Id"] = order.Id.ToString(), ["Key"] = Guid.CreateVersion7().ToString(), ["Revision"] = order.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), ["Material"] = "used",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);
        }

        // 12 legs for two pieces: 30 each, although they lie there at 20
        var done = await app.NowAsync(admin, order);
        Assert.Equal((ProductionStatus.Completed, 2m, 30m), (done.Status, done.CompletedQuantity, done.UnitCost));
        Assert.Equal((0m, 20m, true), (done.Outputs[1].Quantity, done.Outputs[1].UnitCost, done.Outputs[1].IsBooked));
        Assert.Equal((8m, 0m, 2m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, part)).Reserved, (await app.LevelAsync(admin, made)).OnHand));
        Assert.Contains("data-output-used", await client.AssertPageAsync($"/production/Details?id={order.Id}"), StringComparison.Ordinal);

        // taken back, the legs are there again; ended without using them up they stay
        await client.AssertPageAsync($"/production/Cancel?id={order.Id}&output={done.Outputs[1].Id}");
        await app.OrdersAsync(admin, o => o.ReverseAsync(order.Id, done.Outputs[1].Id, "doch noch da"));
        Assert.Equal((12m, 4m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, part)).Reserved));
        await app.OrdersAsync(admin, o => o.CloseAsync(order.Id));
        Assert.Equal((12m, 0m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, part)).Reserved));
    }

    [DatabaseFact]
    public async Task Used_up_components_with_numbers_name_them()
    {
        var (_, admin) = await app.CompanyAsync(tracking: true);
        var made = await app.ItemAsync(admin, "Regal");
        var part = await app.ItemAsync(admin, "Leuchte", 2m, 5m, TrackingMode.Serial, Serials("U-1", "U-2"));
        await app.DispatchAsync();
        await app.BomAsync(admin, made, (part, 1m));
        var order = await app.CompleteAsync(admin, await app.StartedAsync(admin, made, 2m), new CompleteInput { Quantity = 1m, IsFinal = false, Components = [ProductionFactory.Part(part, Serials("U-1"))] });
        using var client = app.ClientAs(admin);
        using (var closed = await client.PostFormAsync($"/production/Close?id={order.Id}", new Dictionary<string, string> { ["Id"] = order.Id.ToString(), ["Key"] = Guid.CreateVersion7().ToString(), ["Material"] = "used" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);
            Assert.Equal($"/production/Complete?id={order.Id}&used=true", closed.Headers.Location?.ToString());
        }

        Assert.Contains($"data-part=\"{part.Id}\"", await client.AssertPageAsync($"/production/Complete?id={order.Id}&used=true"), StringComparison.Ordinal);
        order = await app.CompleteAsync(admin, order, new CompleteInput { Quantity = 0m, Components = [ProductionFactory.Part(part, Serials("U-2"))] });
        Assert.Equal(ProductionStatus.Completed, order.Status);
        Assert.Contains("U-2", order.Outputs[1].Consumed[0].Numbers, StringComparison.Ordinal);
        Assert.Equal((0m, 1m), ((await app.LevelAsync(admin, part)).OnHand, (await app.LevelAsync(admin, made)).OnHand));
    }

    [DatabaseFact]
    public async Task An_order_never_needs_more_than_the_stock_can_book()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Nagel"));
        await app.BomAsync(admin, made, (part, BomRules.MaxQuantity));
        var refused = await Assert.ThrowsAsync<BizException>(() => app.PlannedAsync(admin, made, 11m));
        Assert.Equal(("quantity", nameof(ProductionOrderInput.Quantity), part.Name), (refused.Code, refused.Field, refused.Args[0]));
        var order = await app.PlannedAsync(admin, made, 10m);
        Assert.Equal("quantity", await CodeAsync(() => app.OrdersAsync(admin, o => o.UpdateAsync(order.Id, new ProductionOrderInput { Quantity = 11m }))));
        await app.OrdersAsync(admin, o => o.StartAsync(order.Id));

        // more than a bill may say for one piece, as much as the stock may book
        Assert.Equal(5_000_000m, (await app.OrdersAsync(admin, o => o.SetActualAsync(order.Id, part.Id, 5_000_000m))).Components[0].ActualQuantity);
        Assert.Equal("quantity", await CodeAsync(() => app.OrdersAsync(admin, o => o.SetActualAsync(order.Id, part.Id, 10_000_001m))));
        await app.OrdersAsync(admin, o => o.SetActualAsync(order.Id, part.Id, 10_000_000m));
        Assert.Equal("quantity", await CodeAsync(() => app.CompleteAsync(admin, order, new CompleteInput { Quantity = 11m })));
    }

    [DatabaseFact]
    public async Task An_order_that_cannot_be_booked_stops_no_other()
    {
        var (company, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        var (broken, fine) = (await WaitingAsync(admin, made, 1m), await WaitingAsync(admin, made, 2m));
        await app.DbAsync(admin, db => db.OutputComponent.Where(c => c.Output!.Order!.AppId == broken.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Quantity, 20_000_000m)));
        await app.CatchUpAsync(company);
        Assert.False((await app.NowAsync(admin, broken)).Outputs[0].IsBooked);
        Assert.True((await app.NowAsync(admin, fine)).Outputs[0].IsBooked);

        // and the module can be switched on
        await app.SwitchOffAsync(admin, ModuleIds.Production);
        await app.EnableAsync(admin);
        Assert.Equal(2m, (await app.LevelAsync(admin, made)).OnHand);
    }

    [DatabaseFact]
    public async Task With_require_components_nothing_is_booked_while_somebody_looks_what_is_there()
    {
        var (company, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        await app.SetAsync(admin, ProductionModule.RequireComponents, on: true);
        var order = await WaitingAsync(admin, made, 1m);
        Task? booking = null;
        await app.DbAsync(admin, async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockAllAsync<ProductionOutput>();
            booking = Task.Run(() => app.SyncAsync(company, order));
            Assert.NotSame(booking, await Task.WhenAny(booking, Task.Delay(1500)));
            Assert.Equal(10m, (await app.LevelAsync(admin, part)).OnHand);
            return 0;
        });
        await booking!;
        Assert.Equal(9m, (await app.LevelAsync(admin, part)).OnHand);
    }

    [DatabaseFact]
    public async Task What_the_order_held_is_not_counted_twice_in_the_events_of_the_stock()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 8m, 2m));
        await app.BomAsync(admin, made, (part, 4m));
        var order = await app.CompleteAsync(admin, await app.StartedAsync(admin, made, 2m), new CompleteInput { Quantity = 1m, IsFinal = false });
        await app.CompleteAsync(admin, order);
        await app.OrdersAsync(admin, o => o.ReverseAsync(order.Id, order.Outputs[0].Id, "x"));

        // 8 there and 8 held, 4 and 4, nothing and nothing, and 4 come back for the order that needs them again
        var told = await app.AsAsync(admin, async sp => await sp.GetRequiredService<StockDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.CompanyId == admin.CompanyId && m.Type == StockEvents.MovementBooked).OrderBy(m => m.Id).Select(m => m.Payload).ToListAsync());
        var events = told.Select(p => JsonSerializer.Deserialize<StockMovementEvent>(p, BizJson.Options)!).Where(e => e.ItemAppId == part.Id && e.ReferenceType == ProductionNames.OrderRecord).ToList();
        Assert.Equal([(4m, 0m), (0m, 0m), (4m, 0m)], events.Select(e => (e.OnHand, e.Available)));
    }

    [DatabaseFact]
    public async Task Switched_off_right_before_the_stock_the_orders_hold_nothing_when_the_stock_is_back()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        await app.PlannedAsync(admin, made, 2m);
        await app.DispatchAsync();
        await app.SwitchOffAsync(admin, ModuleIds.Production);
        await app.SwitchOffAsync(admin, ModuleIds.Stock);
        await app.DispatchAsync();
        await app.EnableAsync(admin, ModuleIds.Stock);
        await app.DispatchAsync();
        Assert.Equal(0m, (await app.LevelAsync(admin, part)).Reserved);
        await app.EnableAsync(admin);
        Assert.Equal(2m, (await app.LevelAsync(admin, part)).Reserved);
    }

    [DatabaseFact]
    public async Task Nothing_is_reported_of_an_article_that_cannot_come_into_the_stock()
    {
        var (company, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        var (waiting, planned, order) = (await WaitingAsync(admin, made, 1m), await app.PlannedAsync(admin, made, 1m), await app.StartedAsync(admin, made, 1m));
        await CountAsync(false);
        Assert.Equal("not_tracked", await CodeAsync(() => app.CompleteAsync(admin, order)));
        Assert.Equal("not_tracked", await CodeAsync(() => app.OrdersAsync(admin, o => o.StartAsync(planned.Id))));
        Assert.Equal("not_tracked", await CodeAsync(() => app.PlannedAsync(admin, made, 1m)));
        await CountAsync(true);
        await app.AsAsync(admin, async sp =>
        {
            await sp.GetRequiredService<ItemService>().DeleteAsync(made.Id);
            return 0;
        });
        Assert.Equal("unknown_item", await CodeAsync(() => app.CompleteAsync(admin, order)));
        Assert.Empty((await app.NowAsync(admin, order)).Outputs);

        // reported before the article went, but not booked: its components do not leave alone
        await app.SyncAsync(company, waiting);
        Assert.False((await app.NowAsync(admin, waiting)).Outputs[0].IsBooked);
        Assert.Equal(10m, (await app.LevelAsync(admin, part)).OnHand);

        async Task CountAsync(bool counts) => await app.AsAsync(admin, sp =>
            sp.GetRequiredService<ItemService>().UpdateAsync(made.Id, new ItemInput { Name = made.Name, SalesPrice = 100m, TracksStock = counts }, null));
    }

    [DatabaseFact]
    public async Task Deleted_components_are_taken_out_of_a_bill_one_after_the_other()
    {
        var (_, admin) = await app.CompanyAsync();
        var made = await app.ItemAsync(admin, "Bank");
        var (a, b, c) = (await app.ItemAsync(admin, "A"), await app.ItemAsync(admin, "B"), await app.ItemAsync(admin, "C"));
        await app.BomAsync(admin, made, (a, 1m), (b, 1m), (c, 1m));
        await DeleteAsync(admin, a);
        await DeleteAsync(admin, b);
        Assert.Equal(2, (await app.BomsAsync(admin, s => s.RemoveLineAsync(made.Id, a.Id))).Components);
        Assert.Equal(c.Id, Assert.Single((await app.BomsAsync(admin, s => s.RemoveLineAsync(made.Id, b.Id))).Lines).ComponentId);

        // a new one has to be there
        Assert.Equal("unknown_item", await CodeAsync(() => app.BomsAsync(admin, s => s.SetLineAsync(made.Id, null, new BomLineInput(a.Id, 1m)))));
    }

    [DatabaseFact]
    public async Task The_bill_of_a_deleted_article_can_be_deleted_and_is_not_offered()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        await DeleteAsync(admin, made);
        using var client = app.ClientAs(admin);
        Assert.Contains($"/production/Boms/Edit?id={made.Id}", await client.AssertPageAsync("/production/Boms"), StringComparison.Ordinal);
        Assert.Empty((await app.BomsAsync(admin, s => s.OrderableAsync(ListRequest.Default))).Items);
        var page = $"/production/Boms/Edit?id={made.Id}";
        var html = await client.AssertPageAsync(page);
        Assert.Contains(part.Name, html, StringComparison.Ordinal);
        Assert.Contains("data-bom-gone", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-bom-add", html, StringComparison.Ordinal);
        using (var gone = await client.PostFormAsync(page, new Dictionary<string, string> { ["Id"] = made.Id.ToString() }, page + "&handler=Delete"))
        {
            Assert.Equal(HttpStatusCode.Redirect, gone.StatusCode);
        }

        Assert.Null(await app.BomsAsync(admin, s => s.FindAsync(made.Id)));
    }

    [DatabaseFact]
    public async Task Numbers_of_orders_are_named_only_to_whoever_may_read_them_also_when_the_module_is_off()
    {
        var (company, admin) = await app.CompanyAsync(tracking: true);
        var made = await app.ItemAsync(admin, "Verstaerker", mode: TrackingMode.Serial);
        var part = await app.ItemAsync(admin, "Bein", 10m, 2m);
        await app.BomAsync(admin, made, (part, 1m));
        var number = "N-" + Guid.NewGuid().ToString("N")[..6];
        var order = await app.CompleteAsync(admin, await app.StartedAsync(admin, made, 1m), new CompleteInput { Extensions = ProductionFactory.Numbered(Serials(number)) });
        await app.DispatchAsync();
        var keeper = TestActors.Person(company.Id, "items.read", "stock.read", "tracking.read");
        await NamedAsync();
        await app.SwitchOffAsync(admin, ModuleIds.Production);
        await NamedAsync();

        async Task NamedAsync()
        {
            Assert.Equal((order.Number, null), (await JournalAsync(admin), await JournalAsync(keeper)));
            Assert.Equal((order.Number, null), (await TraceAsync(admin), await TraceAsync(keeper)));
        }

        async Task<string?> JournalAsync(BizActor actor) =>
            Assert.Single((await app.AsAsync(actor, sp => sp.GetRequiredService<StockService>().MovementsAsync(ListRequest.Default, made.Id))).Items).ReferenceLabel;

        async Task<string?> TraceAsync(BizActor actor)
        {
            var serial = Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<SerialService>().FindAsync(number, made.Id)));
            var trace = await app.AsAsync(actor, sp => sp.GetRequiredService<TraceService>().TraceSerialAsync(serial.Id));
            var steps = JsonSerializer.Serialize(trace, BizJson.Options);
            return steps.Contains(order.Number, StringComparison.Ordinal) || steps.Contains(order.Id.ToString("D"), StringComparison.Ordinal) ? order.Number : null;
        }
    }

    [DatabaseFact]
    public async Task An_article_keeps_its_orders_when_its_bill_is_deleted()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        await app.CompleteAsync(admin, await app.StartedAsync(admin, made, 1m));
        await app.BomsAsync(admin, async b =>
        {
            await b.DeleteAsync(made.Id);
            return 0;
        });
        using var client = app.ClientAs(admin);
        Assert.Contains("/production/ItemOrders?id=" + made.Id, await client.AssertPageAsync($"/items/Details?id={made.Id}"), StringComparison.Ordinal);
        Assert.DoesNotContain("/production/ItemOrders", await client.AssertPageAsync($"/items/Details?id={part.Id}"), StringComparison.Ordinal);
    }

    /// <summary>An order of <paramref name="quantity"/> that is reported, while the stock did not hear of it yet.</summary>
    private async Task<ProductionOrderDto> WaitingAsync(BizActor admin, ItemDto made, decimal quantity)
    {
        await app.SetAsync(admin, ProductionModule.BookStock, on: false);
        var order = await app.CompleteAsync(admin, await app.StartedAsync(admin, made, quantity));
        await app.DispatchAsync();
        await app.DbAsync(admin, db => db.ProductionOutput.Where(o => o.Order!.AppId == order.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.BooksStock, true)));
        await app.SetAsync(admin, ProductionModule.BookStock, on: true);
        return order;
    }

    private Task<int> DeleteAsync(BizActor admin, ItemDto item) => app.AsAsync(admin, async sp =>
    {
        await sp.GetRequiredService<ItemService>().DeleteAsync(item.Id);
        return 0;
    });
}
