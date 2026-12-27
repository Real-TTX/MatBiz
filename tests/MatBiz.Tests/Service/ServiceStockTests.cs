using MatBiz.Contracts.Modules;
using MatBiz.Domain.Service;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Service;

/// <summary>What service orders do to the stock (E-09): material is held, leaves once and comes back once; without the module stock everything else goes on.</summary>
[Collection(ServiceCollection.Name)]
public sealed class ServiceStockTests(ServiceFactory app)
{
    [DatabaseFact]
    public async Task Material_is_held_leaves_once_and_comes_back_once()
    {
        var (company, admin) = await app.ServiceCompanyAsync(stock: true);
        var goods = await app.GoodsAsync(admin, 10m);
        var order = await app.OrderAsync(admin);
        await app.MaterialAsync(admin, order, 3m, null, item: goods.Id);
        Assert.Equal((10m, 3m), await app.LevelAsync(admin, goods));

        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Fertig");
        Assert.Equal((7m, 0m), await app.LevelAsync(admin, goods));

        // the events and the hourly job say the same once more: nothing leaves twice
        await app.DispatchAsync();
        await app.JobAsync(company);
        Assert.Equal([-3m], await app.MovementsAsync(admin, goods));

        await app.StatusAsync(admin, order, ServiceOrderStatus.InProgress);
        await app.DispatchAsync();
        Assert.Equal((10m, 3m), await app.LevelAsync(admin, goods));
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Jetzt fertig");
        await app.DispatchAsync();
        Assert.Equal((7m, 0m), await app.LevelAsync(admin, goods));
        Assert.Equal([-3m, 3m, -3m], await app.MovementsAsync(admin, goods));

        // billing takes nothing a second time
        var billed = await app.BillAsync(admin, order);
        await app.IssueAsync(admin, await app.GetAsync(admin, billed.InvoiceId));
        await app.DispatchAsync();
        Assert.Equal((7m, 0m), await app.LevelAsync(admin, goods));
    }

    [DatabaseFact]
    public async Task A_cancelled_order_holds_nothing()
    {
        var (_, admin) = await app.ServiceCompanyAsync(stock: true);
        var goods = await app.GoodsAsync(admin, 10m);
        var order = await app.OrderAsync(admin);
        await app.MaterialAsync(admin, order, 3m, null, item: goods.Id);
        var more = await app.MaterialAsync(admin, order, 4m, null, item: goods.Id);
        Assert.Equal((10m, 7m), await app.LevelAsync(admin, goods));
        var item = more.Items.Single(i => i.Quantity == 4m);
        await app.OrdersAsync(admin, o => o.RemoveItemAsync(order.Id, item.Id, item.Revision));
        Assert.Equal((10m, 3m), await app.LevelAsync(admin, goods));
        await app.StatusAsync(admin, order, ServiceOrderStatus.Cancelled);
        Assert.Equal((10m, 0m), await app.LevelAsync(admin, goods));
        Assert.Empty(await app.MovementsAsync(admin, goods));
    }

    [DatabaseFact]
    public async Task Without_the_stock_orders_go_on_and_nothing_is_booked_later()
    {
        var (company, admin) = await app.ServiceCompanyAsync(stock: true);
        var goods = await app.GoodsAsync(admin, 10m);
        await app.SwitchAsync(company, ModuleIds.Stock, false);
        var done = await app.OrderAsync(admin);
        await app.MaterialAsync(admin, done, 2m, null, item: goods.Id);
        await app.StatusAsync(admin, done, ServiceOrderStatus.Done, "Fertig");
        Assert.False((await app.BillAsync(admin, done)).Existing);
        var open = await app.OrderAsync(admin);
        await app.MaterialAsync(admin, open, 1m, null, item: goods.Id);

        // on again: what is still open is held, what was used meanwhile was never counted
        await app.SwitchAsync(company, ModuleIds.Stock, true);
        await app.DispatchAsync();
        await app.JobAsync(company);
        Assert.Equal((10m, 1m), await app.LevelAsync(admin, goods));
        Assert.Empty(await app.MovementsAsync(admin, goods));
    }
}
