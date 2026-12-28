using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Rental;

/// <summary>What renting out does to the stock (E-12): it leaves once and comes back once, what is missing stays out; without the module stock everything else goes on.</summary>
[Collection(RentalCollection.Name)]
public sealed class RentalStockTests(RentalFactory app)
{
    [DatabaseFact]
    public async Task What_is_out_left_the_stock_once_and_what_is_missing_stays_out()
    {
        var (company, admin) = await app.RentalCompanyAsync(stock: true);
        var goods = await app.GoodsAsync(admin, 10m);
        var chairs = await app.UnitAsync(admin, u => u with { ItemId = goods.Id, Quantity = 10 });
        var contract = await app.DraftAsync(admin, 0, 2, RentalCycle.AtEnd);
        await app.ContractsAsync(admin, c => c.AddLineAsync(contract.Id, new RentalLineInput { UnitId = chairs.Id, Quantity = 4 }));
        await app.ContractsAsync(admin, c => c.ReserveAsync(contract.Id));
        Assert.Equal(10m, await app.OnHandAsync(admin, goods));
        await app.HandOutAsync(admin, contract);
        await app.HandOutAsync(admin, contract);
        Assert.Equal(6m, await app.OnHandAsync(admin, goods));

        // the events and the hourly job say the same once more
        await app.DispatchAsync();
        await app.JobAsync(company);
        var line = (await app.NowAsync(admin, contract)).Lines[0].Id;
        await app.ReturnAsync(admin, contract, new ReturnInput { Lines = [new ReturnLineInput(line, RentalReturnState.Missing, 1)] });
        await app.DispatchAsync();
        await app.JobAsync(company);

        // all of them are taken back, and the missing one leaves once more
        Assert.Equal([-4m, 4m, -1m], await app.MovementsAsync(admin, goods));
        Assert.Equal(9m, await app.OnHandAsync(admin, goods));
        Assert.Equal(9m, (await app.UnitsAsync(admin, u => u.StockAsync(chairs)))!.OnHand);
    }

    [DatabaseFact]
    public async Task What_left_without_the_stock_is_never_booked_and_what_came_back_meanwhile_is()
    {
        var (company, admin) = await app.RentalCompanyAsync(stock: true);
        var goods = await app.GoodsAsync(admin, 10m);
        var (known, unknown) = (await app.UnitAsync(admin, u => u with { ItemId = goods.Id }), await app.UnitAsync(admin, u => u with { ItemId = goods.Id }));
        var before = await app.OutAsync(admin, 1, RentalCycle.AtEnd, known);
        Assert.Equal(9m, await app.OnHandAsync(admin, goods));
        await app.SwitchAsync(company, ModuleIds.Stock, false);
        var meanwhile = await app.OutAsync(admin, 1, RentalCycle.AtEnd, unknown);
        await app.ReturnAsync(admin, before);
        Assert.Null(await app.UnitsAsync(admin, u => u.StockAsync(known)));

        await app.SwitchAsync(company, ModuleIds.Stock, true);
        await app.DispatchAsync();
        Assert.Equal(10m, await app.OnHandAsync(admin, goods));
        await app.ReturnAsync(admin, meanwhile);
        await app.DispatchAsync();
        Assert.Equal([-1m, 1m], await app.MovementsAsync(admin, goods));
    }
}
