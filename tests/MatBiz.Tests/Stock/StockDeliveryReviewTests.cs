using System.Globalization;
using System.Net;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Hosting;
using MatBiz.Stock;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tests.Stock;

/// <summary>What the review of the delivery notes found in the stock (W-02): several of them, more than was ordered, the setting changed, events out of order.</summary>
[Collection(StockCollection.Name)]
public sealed class StockDeliveryReviewTests(StockFactory app)
{
    [DatabaseFact]
    public async Task One_of_several_deliveries_taken_back_is_held_by_the_order_again()
    {
        var (_, admin) = await app.CompanyAsync("Eine zurueck");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 20m);
        var order = await app.ConfirmedAsync(admin, (item, 10m));
        var (first, second) = (await app.ShipAsync(admin, order, 4m), await app.ShipAsync(admin, order, 6m));
        await app.DispatchAsync();
        Assert.Equal((10m, 0m), await FiguresAsync(admin, item.Id));
        await app.TakeBackAsync(admin, second.Id);
        await app.DispatchAsync();
        Assert.Equal((16m, 6m), await FiguresAsync(admin, item.Id));
        await app.TakeBackAsync(admin, first.Id);
        await app.DispatchAsync();
        Assert.Equal((20m, 10m), await FiguresAsync(admin, item.Id));

        // the first of two, with a rest that was never delivered
        var (four, _) = (await app.ShipAsync(admin, order, 4m), await app.ShipAsync(admin, order, 2m));
        await app.DispatchAsync();
        Assert.Equal((14m, 4m), await FiguresAsync(admin, item.Id));
        await app.TakeBackAsync(admin, four.Id);
        await app.DispatchAsync();
        Assert.Equal((18m, 8m), await FiguresAsync(admin, item.Id));
    }

    [DatabaseFact]
    public async Task A_cancelled_order_brings_back_what_it_took_when_it_was_completed()
    {
        var (company, admin) = await app.CompanyAsync("Abgeschlossen und weg");
        await app.IssueOnOrderAsync(company.Id);
        var (_, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 20m);
        var order = await app.ConfirmedAsync(admin, (item, 10m));
        var delivery = await app.ShipAsync(admin, order);
        await CompleteAsync(admin, order.Id);
        await app.DispatchAsync();
        Assert.Equal((10m, 0m), await FiguresAsync(admin, item.Id));

        // open again: what the order took stays out until it is decided what becomes of it
        await app.TakeBackAsync(admin, delivery.Id);
        await app.DispatchAsync();
        Assert.Equal((10m, 0m), await FiguresAsync(admin, item.Id));
        await app.LocationsAsync(admin, l => l.SaveAsync(new LocationInput { Id = north.Id, Code = north.Code, Name = north.Name, IsDefault = true }));
        await app.ActAsync(admin, await app.NowAsync(admin, order.Id), OrderActions.Cancel, "Weg");
        await app.DispatchAsync();
        Assert.Equal((20m, 0m), await FiguresAsync(admin, item.Id));

        // to where it was taken, and once, however often it is told; the completion, late, takes nothing any more
        Assert.Equal(("HL", 20m), (await app.LevelAsync(admin, item.Id)).Locations.Where(l => l.OnHand != 0m).Select(l => (l.Code, l.OnHand)).Single());
        await app.DeliverAsync(company, await app.EnvelopeAsync(company, SalesEvents.OrderCancelled, order.Id));
        await app.DeliverAsync(company, await app.EnvelopeAsync(company, SalesEvents.OrderCompleted, order.Id));
        Assert.Equal((20m, 0m), await FiguresAsync(admin, item.Id));

        // everything told only at the end
        var late = await app.ConfirmedAsync(admin, (item, 10m));
        delivery = await app.ShipAsync(admin, late);
        await CompleteAsync(admin, late.Id);
        await app.TakeBackAsync(admin, delivery.Id);
        await app.ActAsync(admin, await app.NowAsync(admin, late.Id), OrderActions.Cancel, "Weg");
        await app.DispatchAsync();
        Assert.Equal((20m, 0m), await FiguresAsync(admin, item.Id));
        Assert.Equal(0, await app.DbAsync(company.Id, db => db.StockMovement.CountAsync(m => m.ReferenceId == late.Id)));
    }

    [DatabaseFact]
    public async Task A_completed_order_takes_out_all_that_was_delivered_and_brings_nothing_back()
    {
        var (company, admin) = await app.CompanyAsync("Zu viel");
        await app.AllowOverAsync(company.Id);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 20m);
        var order = await app.ConfirmedAsync(admin, (item, 10m));
        await app.ShipAsync(admin, order, 12m);
        await app.DispatchAsync();
        Assert.Equal((8m, 0m), await FiguresAsync(admin, item.Id));
        await app.IssueOnOrderAsync(company.Id);
        await CompleteAsync(admin, order.Id);
        await app.DispatchAsync();
        Assert.Equal((8m, 0m), await FiguresAsync(admin, item.Id));
        Assert.Equal(0, await app.DbAsync(company.Id, db => db.StockMovement.CountAsync(m => m.ReferenceType == SalesDocuments.Order)));

        // orders take the goods out from the start: the two pieces more go out with it as well
        var second = await app.ItemAsync(admin, "Kabel");
        await app.BookAsync(admin, second.Id, 20m);
        order = await app.ConfirmedAsync(admin, (second, 10m));
        await app.ShipAsync(admin, order, 12m);
        await CompleteAsync(admin, order.Id);
        await app.DispatchAsync();
        Assert.Equal((8m, 0m), await FiguresAsync(admin, second.Id));

        // the same item on two lines, more of the first one: each line counts for itself
        var third = await app.ItemAsync(admin, "Stecker");
        await app.BookAsync(admin, third.Id, 20m);
        order = await app.ConfirmedAsync(admin, (third, 5m), (third, 5m));
        await app.ShipAsync(admin, order, 7m);
        await CompleteAsync(admin, order.Id);
        await app.DispatchAsync();
        Assert.Equal((8m, 0m), await FiguresAsync(admin, third.Id));
    }

    [DatabaseFact]
    public async Task Two_waiting_deliveries_take_the_goods_from_where_the_order_held_them()
    {
        var (_, admin) = await app.CompanyAsync("Ein Ort");
        var (_, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m);
        var order = await app.ConfirmedAsync(admin, (item, 10m));
        await app.LocationsAsync(admin, l => l.SaveAsync(new LocationInput { Id = north.Id, Code = north.Code, Name = north.Name, IsDefault = true }));
        await app.ShipAsync(admin, order, 4m);
        await app.ShipAsync(admin, order, 6m);
        await app.DispatchAsync();
        var level = await app.LevelAsync(admin, item.Id);
        Assert.Equal((0m, 0m), (level.OnHand, level.Reserved));
        Assert.DoesNotContain(level.Locations, l => l.OnHand != 0m);
    }

    [DatabaseFact]
    public async Task A_completion_told_after_the_cancelled_delivery_holds_nothing_it_took_out()
    {
        var (company, admin) = await app.CompanyAsync("Verspaetet");
        await app.IssueOnOrderAsync(company.Id);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 20m);
        var order = await app.ConfirmedAsync(admin, (item, 10m));
        var delivery = await app.ShipAsync(admin, order);
        await CompleteAsync(admin, order.Id);
        await app.TakeBackAsync(admin, delivery.Id);
        await app.DeliverGoodsAsync(company, await app.EnvelopeAsync(company, SalesEvents.DeliveryCancelled, delivery.Id));
        await app.DeliverAsync(company, await app.EnvelopeAsync(company, SalesEvents.OrderCompleted, order.Id));
        Assert.Equal((10m, 0m), await FiguresAsync(admin, item.Id));
        await app.DispatchAsync();
        Assert.Equal((10m, 0m), await FiguresAsync(admin, item.Id));
    }

    [DatabaseFact]
    public async Task What_a_line_holds_does_not_change_with_another_line_of_the_same_item()
    {
        var (company, admin) = await app.CompanyAsync("Zwei Zeilen");
        await app.AllowOverAsync(company.Id);
        var (item, other) = (await app.ItemAsync(admin), await app.ItemAsync(admin, "Kabel"));
        await app.BookAsync(admin, item.Id, 30m);
        await app.BookAsync(admin, other.Id, 30m);
        var order = await app.ConfirmedAsync(admin, (item, 5m), (item, 5m), (other, 3m));
        await app.ShipAsync(admin, order, 7m);
        await app.DispatchAsync();
        Assert.Equal((23m, 5m), await FiguresAsync(admin, item.Id));
        await app.ShipAsync(admin, order, 0m, 0m, 1m);
        await app.DispatchAsync();
        Assert.Equal(((23m, 5m), (29m, 2m)), (await FiguresAsync(admin, item.Id), await FiguresAsync(admin, other.Id)));

        // pieces that come back with the same order take nothing from what is held for the others
        var (goods, spare) = (await app.ItemAsync(admin, "Stecker"), await app.ItemAsync(admin, "Dose"));
        await app.BookAsync(admin, goods.Id, 30m);
        order = await app.ConfirmedAsync(admin, (goods, 10m), (goods, -2m), (spare, 1m));
        await app.ShipAsync(admin, order, 4m);
        await app.DispatchAsync();
        await app.ShipAsync(admin, order, 0m, 0m, 1m);
        await app.DispatchAsync();
        Assert.Equal((26m, 6m), await FiguresAsync(admin, goods.Id));
    }

    [DatabaseFact]
    public async Task More_pieces_may_come_back_than_the_order_said_but_none_go_out_for_them()
    {
        var (company, admin) = await app.CompanyAsync("Ruecknahme");
        await app.AllowOverAsync(company.Id);
        var (item, old) = (await app.ItemAsync(admin), await app.ItemAsync(admin, "Altgeraet"));
        await app.BookAsync(admin, old.Id, 1m);
        var order = await app.ConfirmedAsync(admin, (item, 5m), (old, -2m));
        var draft = await app.PackAsync(admin, order);
        draft = await app.ChangeAsync(admin, draft, 5m, 2m);
        Assert.Contains((await app.NowAsync(admin, draft.Id)).Problems, p => p.Code == "quantity_exceeds_open");
        Assert.NotNull(await DeliveryKit.CodeAsync(() => app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision))));
        draft = await app.ChangeAsync(admin, draft, 5m, -3m);
        await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision));
        await app.DispatchAsync();
        Assert.Equal(((-5m, 0m), (4m, 0m)), (await FiguresAsync(admin, item.Id), await FiguresAsync(admin, old.Id)));
        Assert.Equal(OrderStates.Delivered, (await app.NowAsync(admin, order.Id)).State);
    }

    [DatabaseFact]
    public async Task A_completed_order_takes_in_what_comes_back_beside_the_goods_that_were_delivered()
    {
        var (company, admin) = await app.CompanyAsync("Tausch");
        var (item, swap) = (await app.ItemAsync(admin), await app.ItemAsync(admin, "Tauschgeraet"));
        await app.BookAsync(admin, item.Id, 20m);
        await app.BookAsync(admin, swap.Id, 20m);
        var orders = new[] { await app.ConfirmedAsync(admin, (item, 10m), (item, -2m)), await app.ConfirmedAsync(admin, (swap, 5m), (swap, -5m)) };
        await app.ShipAsync(admin, orders[0], 10m);
        await app.ShipAsync(admin, orders[1], 5m);
        await app.DispatchAsync();
        Assert.Equal((10m, 15m), ((await FiguresAsync(admin, item.Id)).OnHand, (await FiguresAsync(admin, swap.Id)).OnHand));

        // the setting changes in between: the order takes in what no delivery note did
        await app.IssueOnOrderAsync(company.Id);
        await CompleteAsync(admin, orders[0].Id);
        await CompleteAsync(admin, orders[1].Id);
        await app.DispatchAsync();
        Assert.Equal(((12m, 0m), (20m, 0m)), (await FiguresAsync(admin, item.Id), await FiguresAsync(admin, swap.Id)));
    }

    [DatabaseFact]
    public async Task The_journal_says_the_word_of_a_stocktake_once()
    {
        var (_, admin) = await app.CompanyAsync("Inventur");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 5m);
        var take = await app.StocktakesAsync(admin, t => t.StartAsync(new StocktakeStartInput()));
        take = await app.StocktakesAsync(admin, t => t.SetCountsAsync(take.Id, new StocktakeCountsInput { Counts = [new StocktakeCountInput(item.Id, 4m)], Revision = take.Revision }));
        await app.StocktakesAsync(admin, t => t.PostAsync(take.Id, take.Revision));
        var delivery = await app.ShipAsync(admin, await app.ConfirmedAsync(admin, (item, 1m)));
        await app.DispatchAsync();
        var label = "Inventur " + take.CountDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        foreach (var (language, word, note) in new[] { ("de", "Inventur", "Lieferschein"), ("en", "Stocktake", "Delivery note") })
        {
            // the label was stored in the language of whoever posted it
            using var client = app.ClientAs(admin with { Language = language });
            var html = WebUtility.HtmlDecode(await client.AssertPageAsync("/stock/Movements?view=all&item=" + item.Id));
            Assert.Contains(label, html, StringComparison.Ordinal);
            Assert.DoesNotContain(word + " Inventur", html, StringComparison.Ordinal);
            Assert.Contains(note + " " + delivery.Number, html, StringComparison.Ordinal);
        }
    }

    private async Task CompleteAsync(BizActor actor, Guid order) => await app.ActAsync(actor, await app.NowAsync(actor, order), OrderActions.Complete);

    private async Task<(decimal OnHand, decimal Reserved)> FiguresAsync(BizActor actor, Guid item)
    {
        var level = await app.LevelAsync(actor, item);
        return (level.OnHand, level.Reserved);
    }
}
