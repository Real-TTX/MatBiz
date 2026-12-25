using MatBiz.Contracts.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Demo;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Items;

/// <summary>The demo data of items for „Klangwerk": the items of the mockups, a price from five rolls and a dealer's price, two variants; a second run adds nothing.</summary>
[Collection(ItemsCollection.Name)]
public sealed class ItemsDemoTests(ItemsFactory app)
{
    [DatabaseFact]
    public async Task The_demo_brings_the_items_of_the_mockups_once()
    {
        var (company, _) = await app.CompanyAsync("Klangwerk Demo");
        var system = TestActors.System(company.Id);
        for (var run = 0; run < 2; run++)
        {
            await app.AsAsync(system, sp => sp.GetServices<IDemoData>().OfType<ItemsDemo>().Single().SeedAsync(new DemoContext(new DateOnly(2026, 12, 22)) { CompanyId = company.Id }, CancellationToken.None));
        }

        var admin = TestActors.Admin(company.Id);
        var (all, cable, prices, holder, variants) = await app.AsAsync(admin, async sp =>
        {
            var items = sp.GetRequiredService<ItemService>();
            var all = await items.ListAsync(new ItemQuery());
            var cable = (await items.GetByNumberAsync(ItemsDemo.CableNumber))!;
            var holder = (await items.GetByNumberAsync(ItemsDemo.HolderNumber))!;
            return (all, cable, await sp.GetRequiredService<ItemPriceService>().ListAsync(cable.Id), holder, await sp.GetRequiredService<VariantService>().ListAsync(holder.Id));
        });

        foreach (var (number, price) in new[] { ("A-00142", 89.00m), ("A-00063", 649.00m), ("A-00214", 68.00m), ("A-00118", 420.00m), ("A-00045", 1248.00m), ("L-00004", 85.00m) })
        {
            Assert.Equal(price, Assert.Single(all.Items, i => i.Number == number).SalesPrice);
        }

        Assert.Equal(ItemKind.Service, all.Items.Single(i => i.Number == "L-00004").Kind);
        Assert.Equal(("rolle", "Rolle"), (cable.Unit, cable.UnitLabel));
        Assert.Equal([(5m, 62.00m, (string?)null), (1m, 55.00m, ItemsFactory.Dealer)], prices.Select(p => (p.MinQuantity, p.Price, p.PriceGroup)).OrderBy(p => p.PriceGroup is null ? 0 : 1));
        Assert.Equal(2, variants.Count);
        Assert.Equal(2, holder.VariantCount);
        Assert.Equal(13, all.Total);
    }
}
