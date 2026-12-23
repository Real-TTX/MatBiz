using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Modules;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Stock.Data;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>What goods receipts do to the stock (W-03): in once at their cost, out once when they are taken back, whatever order the events come in.</summary>
[Collection(PurchasingCollection.Name)]
public sealed class GoodsStockTests(PurchasingFactory app)
{
    [DatabaseFact]
    public async Task A_goods_receipt_books_stock_in_once_with_its_cost()
    {
        var (company, admin) = await app.CompanyAsync("Zugang");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 40m);
        var draft = await app.DraftAsync(admin, supplier, input => input with { DiscountPercent = 10m }, (item, 10m));
        var order = await app.ActAsync(admin, draft, PurchaseOrderActions.Place);

        // a draft brings nothing yet
        var receipt = await app.ReceiptsAsync(admin, r => r.CreateDraftAsync(order.Id, new ReceiptInput { Lines = [new ReceiptLineInput(order.Lines[0].Id, 4m)], DeliveryNote = "LS-1" }));
        await app.DispatchAsync();
        Assert.Equal(0m, (await app.LevelAsync(admin, item.Id)).OnHand);
        await app.DocsAsync(admin, d => d.TransitionAsync(receipt.Id, ReceiptActions.Book, receipt.Revision));
        await app.DispatchAsync();
        var level = await app.LevelAsync(admin, item.Id);
        Assert.Equal((4m, (decimal?)36m), (level.OnHand, level.AverageCost));

        // the event again, and by four workers at the same moment
        var received = await app.EnvelopeAsync(company, PurchasingEvents.GoodsReceived, receipt.Id);
        await app.DeliverAsync(company, received);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => app.DeliverAsync(company, received)))).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(4m, (await app.LevelAsync(admin, item.Id)).OnHand);
        var row = Assert.Single(await MovementsAsync(company.Id, item.Id));
        Assert.Equal((StockMovementKind.Receipt, 4m, (decimal?)36m, order.Number), (row.Kind, row.Quantity, row.UnitCost, row.ReferenceLabel));
        Assert.Equal((PurchasingDocuments.Order, (Guid?)order.Id, "WE-2026-0001"), (row.ReferenceType, row.ReferenceId, row.Note));

        // the receipt of the rest came first at eight workers at once
        var rest = await app.ReceiveAsync(admin, order);
        var again = await app.EnvelopeAsync(company, PurchasingEvents.GoodsReceived, rest.Id);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => app.DeliverAsync(company, again)))).WaitAsync(TimeSpan.FromSeconds(60));
        await app.DispatchAsync();
        Assert.Equal(10m, (await app.LevelAsync(admin, item.Id)).OnHand);
    }

    [DatabaseFact]
    public async Task A_reversed_receipt_reopens_the_order_and_takes_the_goods_out()
    {
        var (company, admin) = await app.CompanyAsync("Rueckgabe");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 40m);
        await app.AsAsync(admin, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput { ItemId = item.Id, Quantity = 10m, UnitCost = 20m }));
        var north = await app.AsAsync(admin, sp => sp.GetRequiredService<LocationService>().SaveAsync(new LocationInput { Code = "NORD", Name = "Lager Nord" }));
        var order = await app.PlacedAsync(admin, supplier, (item, 10m));
        var receipt = await app.ReceiptsAsync(admin, r => r.ReceiveAsync(order.Id, new ReceiptInput { LocationId = north.Id }));
        Assert.Equal((PurchaseOrderStates.Received, "Lager Nord"), (await app.StateAsync(admin, order.Id), receipt.LocationName));
        await app.DispatchAsync();
        var level = await app.LevelAsync(admin, item.Id);
        Assert.Equal((20m, (decimal?)30m, 10m), (level.OnHand, level.AverageCost, level.Locations.Single(l => l.Code == "NORD").OnHand));

        await app.ReceiptsAsync(admin, r => r.ReverseAsync(receipt.Id, "Falsche Ware"));
        await app.DispatchAsync();
        level = await app.LevelAsync(admin, item.Id);
        Assert.Equal((10m, (decimal?)20m, 0m), (level.OnHand, level.AverageCost, level.Locations.Where(l => l.Code == "NORD").Sum(l => l.OnHand)));
        Assert.Equal((PurchaseOrderStates.Ordered, 10m), (await app.StateAsync(admin, order.Id), (await app.OpenAsync(admin, order.Id))[0]));

        // both events come again, in whatever order: it stays so
        var (received, reversed) = (await app.EnvelopeAsync(company, PurchasingEvents.GoodsReceived, receipt.Id), await app.EnvelopeAsync(company, PurchasingEvents.GoodsReversed, receipt.Id));
        foreach (var envelope in new[] { reversed, received, reversed })
        {
            await app.DeliverAsync(company, envelope);
        }

        Assert.Equal(10m, (await app.LevelAsync(admin, item.Id)).OnHand);
        Assert.Equal(3, (await MovementsAsync(company.Id, item.Id)).Count);
    }

    [DatabaseFact]
    public async Task A_reversal_that_comes_first_leaves_nothing_behind()
    {
        var (company, admin) = await app.CompanyAsync("Verkehrt");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 40m);
        var order = await app.PlacedAsync(admin, supplier, (item, 10m));
        var receipt = await app.ReceiveAsync(admin, order);
        await app.ReceiptsAsync(admin, r => r.ReverseAsync(receipt.Id, "Falsche Ware"));
        var (received, reversed) = (await app.EnvelopeAsync(company, PurchasingEvents.GoodsReceived, receipt.Id), await app.EnvelopeAsync(company, PurchasingEvents.GoodsReversed, receipt.Id));
        foreach (var envelope in new[] { reversed, reversed, received })
        {
            await app.DeliverAsync(company, envelope);
        }

        await app.DispatchAsync();
        Assert.Equal(0m, (await app.LevelAsync(admin, item.Id)).OnHand);
        Assert.Empty(await MovementsAsync(company.Id, item.Id));

        // both at the same moment, many times
        for (var round = 0; round < 3; round++)
        {
            var next = await app.ReceiveAsync(admin, order);
            await app.ReceiptsAsync(admin, r => r.ReverseAsync(next.Id, "Noch einmal"));
            var events = new[] { await app.EnvelopeAsync(company, PurchasingEvents.GoodsReceived, next.Id), await app.EnvelopeAsync(company, PurchasingEvents.GoodsReversed, next.Id) };
            await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(() => app.DeliverAsync(company, events[i % 2])))).WaitAsync(TimeSpan.FromSeconds(60));
            await app.DispatchAsync();
            Assert.Equal(0m, (await app.LevelAsync(admin, item.Id)).OnHand);
        }
    }

    [DatabaseFact]
    public async Task An_order_in_another_currency_brings_goods_without_a_cost_and_says_so()
    {
        var (company, admin) = await app.CompanyAsync("Dollar");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 50m, currency: "USD");
        var draft = await app.DraftAsync(admin, supplier, input => input with { Currency = "USD" }, (item, 3m));
        Assert.Equal(("USD", 50m), (draft.Currency, draft.Lines[0].UnitPrice));
        var order = await app.ActAsync(admin, draft, PurchaseOrderActions.Place);
        using (var client = app.ClientAs(TestActors.Person(company.Id, PurchasingRights.Receive)))
        {
            Assert.Contains("data-receive-nocost", await client.TextAsync("/purchasing/Receive?id=" + order.Id), StringComparison.Ordinal);
        }

        await app.ReceiveAsync(admin, order);
        await app.DispatchAsync();
        var level = await app.LevelAsync(admin, item.Id);
        Assert.Equal((3m, (decimal?)null), (level.OnHand, level.AverageCost));
        Assert.Null(Assert.Single(await app.EventsAsync<GoodsReceivedEvent>(company.Id, PurchasingEvents.GoodsReceived)).Lines[0].UnitCost);
    }

    [DatabaseFact]
    public async Task What_goods_cost_keeps_the_right_of_the_stock()
    {
        var (company, admin) = await app.CompanyAsync("Kosten");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 47.11m);
        await app.ReceiveAsync(admin, await app.PlacedAsync(admin, supplier, (item, 3m)));
        await app.DispatchAsync();
        using var client = app.ClientAs(TestActors.Person(company.Id, StockModule.Read, "items.read", PurchasingRights.Read));
        foreach (var path in new[] { "/stock/Item?id=" + item.Id, "/stock/Movements", "/api/apps/v1/stock/movements", "/stock" })
        {
            var text = await client.TextAsync(path);
            Assert.False(text.Contains("47.11", StringComparison.Ordinal) || text.Contains("47,11", StringComparison.Ordinal), path + " shows the cost");
        }
    }

    [DatabaseFact]
    public async Task Without_the_stock_orders_and_receipts_go_on_and_nothing_is_proposed()
    {
        var (company, admin) = await app.CompanyAsync("Ohne Lager");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 40m);
        await app.LevelsAsync(admin, item, 1m, 5m);
        Assert.Contains("/purchasing/Reorder", await PageAsync("/purchasing"), StringComparison.Ordinal);
        await app.SwitchOffAsync(admin, ModuleIds.Stock);
        var order = await app.PlacedAsync(admin, supplier, (item, 10m));
        using (var client = app.ClientAs(admin))
        {
            Assert.DoesNotContain("/purchasing/Reorder", await client.TextAsync("/purchasing"), StringComparison.Ordinal);
            Assert.DoesNotContain("name=\"LocationId\"", await client.TextAsync("/purchasing/Receive?id=" + order.Id), StringComparison.Ordinal);
            using var proposal = await client.GetAsync(new Uri("/purchasing/Reorder", UriKind.Relative));
            using var api = await client.GetAsync(new Uri(PurchasingFactory.Api + "reorder-proposal", UriKind.Relative));
            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.UnprocessableEntity), (proposal.StatusCode, api.StatusCode));
        }

        var receipt = await app.ReceiveAsync(admin, order, 4m);
        Assert.Equal((ReceiptStates.Booked, PurchaseOrderStates.PartiallyReceived), (receipt.State, await app.StateAsync(admin, order.Id)));
        await app.ReceiptsAsync(admin, r => r.ReverseAsync(receipt.Id, "Falsch"));
        await app.ReceiveAsync(admin, order);
        Assert.Equal(PurchaseOrderStates.Received, await app.StateAsync(admin, order.Id));
        await app.DispatchAsync();

        async Task<string> PageAsync(string path)
        {
            using var client = app.ClientAs(admin);
            return await client.TextAsync(path);
        }
    }

    [DatabaseFact]
    public async Task Without_purchasing_the_pages_of_the_stock_are_as_before()
    {
        var (company, admin) = await app.CompanyAsync("Ohne Einkauf");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        var other = await app.ItemAsync(admin, "Kabel");
        await app.ConditionAsync(admin, supplier, item, 40m);
        await app.ConditionAsync(admin, supplier, other, 5m);
        await app.LevelsAsync(admin, item, 1m, 5m);
        await app.LevelsAsync(admin, other, 1m, 5m);
        var order = await app.PlacedAsync(admin, supplier, (item, 4m));
        using var client = app.ClientAs(admin);
        string[] additions = ["stock-reorder", "data-figure-ordered", "value=\"ordered\"", order.Number!];
        var with = await client.TextAsync("/stock");
        Assert.All(additions, text => Assert.Contains(text, with, StringComparison.Ordinal));
        Assert.Contains("Kabel", await client.TextAsync("/stock?show=low&view=all"), StringComparison.Ordinal);
        var way = await client.TextAsync("/stock?show=ordered&view=all");
        Assert.Contains($"/stock/Item?id={item.Id}", way[..way.IndexOf("stock-latest", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.DoesNotContain($"/stock/Item?id={other.Id}", way[..way.IndexOf("stock-latest", StringComparison.Ordinal)], StringComparison.Ordinal);

        // whoever may not read orders sees how much comes, not with which order, and no proposal
        using (var worker = app.ClientAs(TestActors.Person(company.Id, StockModule.Read, "items.read")))
        {
            var text = await worker.TextAsync("/stock");
            Assert.DoesNotContain(order.Number!, text, StringComparison.Ordinal);
            Assert.DoesNotContain("stock-reorder", text, StringComparison.Ordinal);
            Assert.Contains("data-figure-ordered", text, StringComparison.Ordinal);
        }

        await app.SwitchOffAsync(admin, ModuleIds.Purchasing);
        var without = await client.TextAsync("/stock");
        Assert.All(additions, text => Assert.DoesNotContain(text, without, StringComparison.Ordinal));
    }

    private Task<List<(StockMovementKind Kind, decimal Quantity, decimal? UnitCost, string? ReferenceType, Guid? ReferenceId, string? ReferenceLabel, string? Note)>> MovementsAsync(long company, Guid item) =>
        app.AsAsync(TestActors.Admin(company), async sp => (await sp.GetRequiredService<StockDbContext>().StockMovement.AsNoTracking().Where(m => m.ItemId == item).OrderBy(m => m.Id).ToListAsync())
            .Select(m => (m.Kind, m.Quantity, m.UnitCost, m.ReferenceType, m.ReferenceId, m.ReferenceLabel, m.Note)).ToList());
}
