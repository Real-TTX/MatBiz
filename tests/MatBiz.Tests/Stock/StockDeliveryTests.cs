using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Items;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Sales;
using MatBiz.Stock;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Stock;

/// <summary>What delivery notes do to the stock (W-02): out once, back once, whatever order the events come in, and never beside a completed order.</summary>
[Collection(StockCollection.Name)]
public sealed class StockDeliveryTests(StockFactory app)
{
    [DatabaseFact]
    public async Task Issuing_a_delivery_books_stock_out_once()
    {
        var (company, admin) = await app.CompanyAsync("Lieferung");
        var (item, service) = (await app.ItemAsync(admin), await app.ServiceAsync(admin));
        await app.BookAsync(admin, item.Id, 12m, 40m);
        var order = await app.ConfirmedAsync(admin, (item, 10m), (service, 2m));
        Assert.Equal((12m, 10m), await FiguresAsync(admin, item.Id));

        // a draft takes nothing out yet
        var draft = await app.PackAsync(admin, order, 4m, 1m);
        await app.DispatchAsync();
        Assert.Equal((12m, 10m), await FiguresAsync(admin, item.Id));
        var delivery = await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision));
        await app.DispatchAsync();
        Assert.Equal((8m, 6m), await FiguresAsync(admin, item.Id));

        // the event once more, and by two workers at the same moment: nothing changes
        var issued = await app.EnvelopeAsync(company, SalesEvents.DeliveryIssued, delivery.Id);
        await app.DeliverGoodsAsync(company, issued);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => app.DeliverGoodsAsync(company, issued))));
        Assert.Equal((8m, 6m), await FiguresAsync(admin, item.Id));
        var row = Assert.Single(await app.DbAsync(company.Id, db => db.StockMovement.AsNoTracking().Where(m => m.EventId == issued.Id).ToListAsync()));
        Assert.Equal((StockMovementKind.Issue, -4m, SalesDocuments.Delivery, (Guid?)delivery.Id, delivery.Number), (row.Kind, row.Quantity, row.ReferenceType, row.ReferenceId, row.ReferenceLabel));

        // the rest, then the order is completed: it lets go and books nothing more
        await app.ShipAsync(admin, order);
        await app.ActAsync(admin, await app.NowAsync(admin, order.Id), OrderActions.Complete);
        await app.DispatchAsync();
        Assert.Equal((2m, 0m), await FiguresAsync(admin, item.Id));
        Assert.Equal(2, await app.DbAsync(company.Id, db => db.StockMovement.CountAsync(m => m.Kind == StockMovementKind.Issue)));
    }

    [DatabaseFact]
    public async Task First_deliveries_by_many_workers_at_once_book_once()
    {
        var (company, admin) = await app.CompanyAsync("Viele Arbeiter");
        var (item, other) = (await app.ItemAsync(admin), await app.ItemAsync(admin, "Kabel"));
        await app.BookAsync(admin, item.Id, 100m);
        for (var round = 0; round < 3; round++)
        {
            // two delivery notes of the order and the same event several times, nobody was told before
            var order = await app.ConfirmedAsync(admin, (item, 10m), (other, 2m));
            var (first, second) = (await app.ShipAsync(admin, order, 4m, 2m), await app.ShipAsync(admin, order, 6m));
            var events = new[] { await app.EnvelopeAsync(company, SalesEvents.DeliveryIssued, first.Id), await app.EnvelopeAsync(company, SalesEvents.DeliveryIssued, second.Id) };
            await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(() => app.DeliverGoodsAsync(company, events[i % 2])))).WaitAsync(TimeSpan.FromSeconds(60));
            await app.DispatchAsync();
            Assert.Equal((100m - (10m * (round + 1)), 0m), await FiguresAsync(admin, item.Id));

            // there is none of the other one: below zero, not an error
            Assert.Equal((-2m * (round + 1), 0m), await FiguresAsync(admin, other.Id));
        }
    }

    [DatabaseFact]
    public async Task Cancelling_a_delivery_brings_the_goods_back_and_reopens_the_order()
    {
        var (company, admin) = await app.CompanyAsync("Zurueck");
        var (_, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m, 25m);
        var order = await app.ConfirmedAsync(admin, (item, 10m));
        var delivery = await app.ShipAsync(admin, order);
        await app.DispatchAsync();
        Assert.Equal((0m, 0m), await FiguresAsync(admin, item.Id));

        // another location is the default one meanwhile: the goods still come back to where they were taken, at their price
        await app.LocationsAsync(admin, l => l.SaveAsync(new LocationInput { Id = north.Id, Code = north.Code, Name = north.Name, IsDefault = true }));
        await app.TakeBackAsync(admin, delivery.Id);
        await app.DispatchAsync();
        var level = await app.LevelAsync(admin, item.Id);
        Assert.Equal((10m, 10m, 25m), (level.OnHand, level.Reserved, level.AverageCost));
        Assert.Equal(("HL", 10m), level.Locations.Where(l => l.OnHand != 0m).Select(l => (l.Code, l.OnHand)).Single());
        Assert.Equal((OrderStates.Confirmed, 10m), ((await app.NowAsync(admin, order.Id)).State, (await app.OpenAsync(admin, order.Id)).Single()));

        // both events come again, in whatever order: it stays so
        var (issued, cancelled) = (await app.EnvelopeAsync(company, SalesEvents.DeliveryIssued, delivery.Id), await app.EnvelopeAsync(company, SalesEvents.DeliveryCancelled, delivery.Id));
        foreach (var envelope in new[] { cancelled, issued, cancelled })
        {
            await app.DeliverGoodsAsync(company, envelope);
        }

        Assert.Equal((10m, 10m), await FiguresAsync(admin, item.Id));
        Assert.Equal(2, await app.DbAsync(company.Id, db => db.StockMovement.CountAsync(m => m.ReferenceId == delivery.Id)));
    }

    [DatabaseFact]
    public async Task A_cancellation_that_comes_before_its_issue_books_nothing()
    {
        var (company, admin) = await app.CompanyAsync("Verkehrt");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m);
        var order = await app.ConfirmedAsync(admin, (item, 6m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        await app.TakeBackAsync(admin, delivery.Id);
        await app.DeliverGoodsAsync(company, await app.EnvelopeAsync(company, SalesEvents.DeliveryCancelled, delivery.Id));
        await app.DeliverGoodsAsync(company, await app.EnvelopeAsync(company, SalesEvents.DeliveryIssued, delivery.Id));
        await app.DispatchAsync();
        Assert.Equal((10m, 6m), await FiguresAsync(admin, item.Id));
        Assert.Equal(0, await app.DbAsync(company.Id, db => db.StockMovement.CountAsync(m => m.ReferenceId == delivery.Id)));

        // and so does a completion that is told before the delivery note it stands on
        var second = await app.ShipAsync(admin, order, 4m);
        await app.ActAsync(admin, await app.NowAsync(admin, order.Id), OrderActions.Complete);
        await app.DeliverAsync(company, await app.EnvelopeAsync(company, SalesEvents.OrderCompleted, order.Id));
        Assert.Equal((10m, 0m), await FiguresAsync(admin, item.Id));
        await app.DeliverGoodsAsync(company, await app.EnvelopeAsync(company, SalesEvents.DeliveryIssued, second.Id));
        await app.DispatchAsync();
        Assert.Equal((6m, 0m), await FiguresAsync(admin, item.Id));

        // the confirmation, late: nothing is held for an order that is completed
        await app.DeliverAsync(company, await app.EnvelopeAsync(company, SalesEvents.OrderConfirmed, order.Id));
        Assert.Equal((6m, 0m), await FiguresAsync(admin, item.Id));
    }

    [DatabaseFact]
    public async Task With_issueOn_order_a_delivery_books_nothing()
    {
        var (company, admin) = await app.CompanyAsync("Beim Auftrag");
        await app.IssueOnOrderAsync(company.Id);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 12m);
        var order = await app.ConfirmedAsync(admin, (item, 10m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        await app.DispatchAsync();
        Assert.Equal((12m, 10m), await FiguresAsync(admin, item.Id));

        // taken back, nothing comes back; delivered again and completed, all of it goes out with the order
        await app.TakeBackAsync(admin, delivery.Id);
        await app.DispatchAsync();
        Assert.Equal((12m, 10m), await FiguresAsync(admin, item.Id));
        await app.ShipAsync(admin, order, 3m);
        await app.ActAsync(admin, await app.NowAsync(admin, order.Id), OrderActions.Complete);
        await app.DispatchAsync();
        Assert.Equal((2m, 0m), await FiguresAsync(admin, item.Id));
        Assert.Equal([SalesDocuments.Order], await app.DbAsync(company.Id, db => db.StockMovement.Where(m => m.ReferenceType != null).Select(m => m.ReferenceType!).Distinct().ToListAsync()));
    }

    [DatabaseFact]
    public async Task A_setting_changed_in_the_middle_of_an_order_takes_nothing_out_twice()
    {
        var (company, admin) = await app.CompanyAsync("Umgestellt");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 30m);

        // four went out with a delivery note, then orders take the goods: only the other six are left for this one
        var order = await app.ConfirmedAsync(admin, (item, 10m));
        await app.ShipAsync(admin, order, 4m);
        await app.DispatchAsync();
        await app.IssueOnOrderAsync(company.Id);
        await app.ShipAsync(admin, order);
        await app.ActAsync(admin, await app.NowAsync(admin, order.Id), OrderActions.Complete);
        await app.DispatchAsync();
        Assert.Equal((20m, 0m), await FiguresAsync(admin, item.Id));

        // the other way round: the completed order took all ten, a delivery note issued after that takes nothing
        var second = await app.ConfirmedAsync(admin, (item, 10m));
        var draft = await app.PackAsync(admin, second, 4m);
        await app.ActAsync(admin, await app.NowAsync(admin, second.Id), OrderActions.Complete);
        await app.DispatchAsync();
        Assert.Equal((10m, 0m), await FiguresAsync(admin, item.Id));
        await app.SetAsync(company.Id, (StockModule.IssueOn, StockModule.IssueOnDelivery));
        await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision));
        await app.DispatchAsync();
        Assert.Equal((10m, 0m), await FiguresAsync(admin, item.Id));
    }

    [DatabaseFact]
    public async Task Without_the_setting_deliveries_book_nothing()
    {
        var (company, admin) = await app.CompanyAsync("Ohne Verkauf");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 5m);
        await app.SetAsync(company.Id, (StockModule.BookSales, "false"));
        var delivery = await app.ShipAsync(admin, await app.ConfirmedAsync(admin, (item, 2m)));
        await app.DispatchAsync();
        await app.TakeBackAsync(admin, delivery.Id);
        await app.DispatchAsync();
        Assert.Equal((5m, 0m), await FiguresAsync(admin, item.Id));
    }

    [DatabaseFact]
    public async Task With_the_stock_off_deliveries_are_issued_and_nothing_is_missing()
    {
        var (company, admin) = await app.CompanyAsync("Ohne Lager");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 5m);
        var order = await app.ConfirmedAsync(admin, (item, 8m));
        using var client = app.ClientAs(admin);

        // on: a line that takes more than there is says so in the draft, for whoever may see the stock
        var draft = await app.PackAsync(admin, order, 7m);
        var edit = "/sales/Deliveries/Edit?id=" + draft.Id;
        Assert.Contains("Nur 5\u00a0Stk auf Lager", await client.AssertPageAsync(edit), StringComparison.Ordinal);
        using (var packer = app.ClientAs(TestActors.Person(company.Id, SalesModule.DeliveriesRead, SalesModule.DeliveriesWrite)))
        {
            Assert.DoesNotContain("data-doc-line-note", await packer.AssertPageAsync(edit), StringComparison.Ordinal);
        }

        await app.SwitchOffAsync(admin, ModuleIds.Stock);
        Assert.DoesNotContain("data-doc-line-note", await client.AssertPageAsync(edit), StringComparison.Ordinal);
        var delivery = await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision));
        await app.DispatchAsync();
        Assert.Equal(("LS-2026-0001", OrderStates.PartlyDelivered), (delivery.Number, (await app.NowAsync(admin, order.Id)).State));
        foreach (var path in new[] { "/sales/Deliveries", "/sales/Deliveries/Details?id=" + delivery.Id, "/sales/OrderDeliveries?id=" + order.Id, "/sales/Orders/Details?id=" + order.Id })
        {
            Assert.DoesNotContain("/stock", await client.AssertPageAsync(path), StringComparison.Ordinal);
        }

        // back on: nothing is booked afterwards, only the rest of the order is held
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Stock, withRequirements: false));
        await app.DispatchAsync();
        Assert.Equal((5m, 1m), await FiguresAsync(admin, item.Id));
    }

    [DatabaseFact]
    public async Task An_event_that_comes_while_sales_is_off_books_what_it_says()
    {
        var (company, admin) = await app.CompanyAsync("Verkauf aus");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m);
        var order = await app.ConfirmedAsync(admin, (item, 8m));
        var delivery = await app.ShipAsync(admin, order, 3m);
        await app.SwitchOffAsync(admin, ModuleIds.Sales);
        await app.DeliverGoodsAsync(company, await app.EnvelopeAsync(company, SalesEvents.DeliveryIssued, delivery.Id));
        Assert.Equal((7m, 5m), await FiguresAsync(admin, item.Id));
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Sales, withRequirements: false));
        await app.DispatchAsync();
        Assert.Equal((7m, 5m), await FiguresAsync(admin, item.Id));
    }

    [DatabaseFact]
    public async Task The_journal_names_the_delivery_note_for_whoever_may_read_it()
    {
        var (company, admin) = await app.CompanyAsync("Journal");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m);
        var delivery = await app.ShipAsync(admin, await app.ConfirmedAsync(admin, (item, 4m)), 3m);
        await app.DispatchAsync();
        var path = "/stock/Movements?view=all&item=" + item.Id;
        using (var client = app.ClientAs(admin))
        {
            var html = await client.AssertPageAsync(path);
            Assert.Contains("Lieferschein " + delivery.Number, html, StringComparison.Ordinal);
            Assert.Contains(delivery.Id.ToString("D"), html, StringComparison.OrdinalIgnoreCase);
        }

        using var worker = app.ClientAs(TestActors.Person(company.Id, ItemsModule.Read, StockModule.Read, SalesModule.OrdersRead));
        foreach (var hidden in new[] { path, StockFactory.Api + "movements" })
        {
            var text = await worker.TextAsync(hidden);
            Assert.DoesNotContain(delivery.Number!, text, StringComparison.Ordinal);
            Assert.DoesNotContain(delivery.Id.ToString("D"), text, StringComparison.OrdinalIgnoreCase);
        }

        using var off = await worker.GetAsync(new Uri("/sales/Deliveries/Details?id=" + delivery.Id, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, off.StatusCode);
    }

    private async Task<(decimal OnHand, decimal Reserved)> FiguresAsync(BizActor actor, Guid item)
    {
        var level = await app.LevelAsync(actor, item);
        return (level.OnHand, level.Reserved);
    }
}
