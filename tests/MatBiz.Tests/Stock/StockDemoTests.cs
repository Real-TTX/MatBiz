using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Demo;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Stock;

/// <summary>The demo data of the stock for „Klangwerk": three locations, the opening stock, what the demo orders hold; a second run adds nothing.</summary>
public sealed class StockDemoTests
{
    [DatabaseFact]
    public async Task The_demo_brings_a_stock_that_fits_the_orders_once()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        Task<T> StockAsync<T>(Func<MatBiz.Stock.Business.StockService, Task<T>> action) => app.AsAsync(admin, sp => action(sp.GetRequiredService<MatBiz.Stock.Business.StockService>()));

        var before = await StatesAsync();
        Assert.Contains("A-00142 48/24/24", before);
        Assert.Contains("A-00063 2/3/-1", before);
        var sum = await StockAsync(s => s.SummaryAsync());
        Assert.Equal((3, 1, 1), (sum.Locations.Count, sum.Shortages, sum.ReservedOrders));
        Assert.True(sum.BelowReorderLevel >= 1);
        Assert.True(sum.Value > 0m);
        var journal = await StockAsync(s => s.MovementsAsync(ListRequest.Default with { PageSize = 100 }));
        Assert.Contains(journal.Items, m => m.Kind == StockMovementKind.Transfer);
        Assert.Contains(journal.Items, m => m.Kind == StockMovementKind.Adjustment);

        await seeder.RunAsync();
        Assert.Equal(before, await StatesAsync());
        Assert.Equal(journal.Total, (await StockAsync(s => s.MovementsAsync(ListRequest.Default))).Total);

        async Task<List<string>> StatesAsync()
        {
            var (items, _) = await StockAsync(s => s.PickAsync(null, 1, 100));
            return [.. items.Select(i => $"{i.ItemNumber} {i.OnHand:0}/{i.Reserved:0}/{i.Available:0}")];
        }
    }
}
