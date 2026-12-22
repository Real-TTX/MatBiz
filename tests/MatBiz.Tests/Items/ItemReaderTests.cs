using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Domain;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Items;

/// <summary>
/// The read contract <see cref="IItemReader"/> for other modules: the price of a line for quantity, group and day in the price mode of the document,
/// the protected purchase price, the search, and the empty contract while the module is off.
/// </summary>
[Collection(ItemsCollection.Name)]
public sealed class ItemReaderTests(ItemsFactory app)
{
    [DatabaseFact]
    public async Task LineAsync_gives_the_price_that_fits_in_the_mode_of_the_document()
    {
        var (_, admin) = await app.CompanyAsync("Zeilen");
        var day = new DateOnly(2026, 12, 22);
        var (foil, box) = await app.AsAsync(admin, async sp =>
        {
            var items = sp.GetRequiredService<ItemService>();
            var prices = sp.GetRequiredService<ItemPriceService>();
            var foil = await items.CreateAsync(new ItemInput { Name = "Stretchfolie", SalesPrice = 15.00m, ShortDescription = "500 mm, 23 my", Unit = "rolle" });
            await prices.AddAsync(foil.Id, new ItemPriceInput(10m, 13.00m));
            await prices.AddAsync(foil.Id, new ItemPriceInput(1m, 12.00m, ItemsFactory.Dealer));
            await prices.AddAsync(foil.Id, new ItemPriceInput(1m, 5.00m, null, new DateOnly(2020, 1, 1), new DateOnly(2020, 12, 31)));
            var box = await items.CreateAsync(new ItemInput { Name = "Karton", SalesPrice = 100.00m, RateClass = "standard" });

            // a group the list does not know is refused
            var wrong = await Assert.ThrowsAsync<BizException>(() => prices.AddAsync(foil.Id, new ItemPriceInput(1m, 1m, "gibts-nicht")));
            Assert.Equal(("unknown_price_group", "PriceGroup"), (wrong.Code, wrong.Field));
            return (foil, box);
        });

        async Task<ItemLine> LineAsync(Guid item, decimal quantity, string? group = null, PriceMode mode = PriceMode.Net) =>
            (await app.AsAsync(admin, sp => sp.GetRequiredService<IItemReader>().LineAsync(new ItemLineRequest(item, quantity, group, day, mode))))!;

        Assert.Equal((15.00m, false), ((await LineAsync(foil.Id, 1m)).UnitPrice, (await LineAsync(foil.Id, 1m)).FromTier));
        Assert.Equal((13.00m, true), ((await LineAsync(foil.Id, 10m)).UnitPrice, (await LineAsync(foil.Id, 10m)).FromTier));
        Assert.Equal(12.00m, (await LineAsync(foil.Id, 1m, ItemsFactory.Dealer)).UnitPrice);
        Assert.Equal(12.00m, (await LineAsync(foil.Id, 50m, ItemsFactory.Dealer)).UnitPrice);

        var line = await LineAsync(foil.Id, 1m);
        Assert.Equal(("A-00001", "Stretchfolie", "500 mm, 23 my", "rolle", "standard", true), (line.Number, line.Name, line.Description, line.Unit, line.RateClass, line.TracksStock));

        // a net price for a gross document: 100.00 at 19 % gives 119.00
        Assert.Equal(119.00m, (await LineAsync(box.Id, 1m, mode: PriceMode.Gross)).UnitPrice);
        Assert.Null(await app.AsAsync(admin, sp => sp.GetRequiredService<IItemReader>().LineAsync(new ItemLineRequest(Guid.NewGuid(), 1m, null, day, PriceMode.Net))));

        // the API asks the same
        var viaApi = await app.ClientAs(admin).GetJsonAsync<ItemLine>($"/api/apps/v1/items/{box.Id}/line?quantity=2&day=2026-12-22&priceMode=Gross");
        Assert.Equal(119.00m, viaApi.UnitPrice);
    }

    [DatabaseFact]
    public async Task The_purchase_price_is_missing_without_the_right_and_the_search_finds_active_items()
    {
        var (company, admin) = await app.CompanyAsync("Leser");
        var (cable, _) = await app.AsAsync(admin, async sp =>
        {
            var items = sp.GetRequiredService<ItemService>();
            var cable = await items.CreateAsync(new ItemInput { Name = "Lautsprecherkabel", PurchasePrice = 31m, SalesPrice = 68m, Gtin = "4006381333931" });
            var old = await items.CreateAsync(new ItemInput { Name = "Lautsprecherkabel alt", Status = ItemStatus.Discontinued });
            return (cable, old);
        });

        var withRight = await app.AsAsync(admin, sp => sp.GetRequiredService<IItemReader>().FindAsync(cable.Id));
        Assert.Equal(31m, withRight!.PurchasePrice);
        var without = await app.AsAsync(TestActors.Person(company.Id), sp => sp.GetRequiredService<IItemReader>().FindManyAsync([cable.Id, Guid.NewGuid()]));
        Assert.Null(Assert.Single(without).PurchasePrice);

        var reader = (Func<IServiceProvider, IItemReader>)(sp => sp.GetRequiredService<IItemReader>());
        Assert.Equal([cable.Id], (await app.AsAsync(admin, sp => reader(sp).SearchAsync("sprecher"))).Select(i => i.AppId));
        Assert.Equal([cable.Id], (await app.AsAsync(admin, sp => reader(sp).SearchAsync("4006381333931"))).Select(i => i.AppId));
        Assert.Equal([cable.Id], (await app.AsAsync(admin, sp => reader(sp).SearchAsync(cable.Number))).Select(i => i.AppId));
        Assert.Empty(await app.AsAsync(admin, sp => reader(sp).SearchAsync("400638133")));
        Assert.Empty(await app.AsAsync(admin, sp => reader(sp).SearchAsync("sprecher", kind: ItemKind.Service)));
    }

    [DatabaseFact]
    public async Task Switched_off_the_module_is_not_available()
    {
        var (_, admin) = await app.CompanyAsync("Aus");
        var item = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Kabel" }));
        Assert.True(await app.AsAsync(admin, sp => Task.FromResult(sp.GetRequiredService<IItemReader>().Available)));

        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Items));
        var (available, found) = await app.AsAsync(admin, async sp =>
        {
            var reader = sp.GetRequiredService<IItemReader>();
            return (reader.Available, await reader.FindAsync(item.Id));
        });
        Assert.False(available);
        Assert.Null(found);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Items, withRequirements: false));
        Assert.NotNull(await app.AsAsync(admin, sp => sp.GetRequiredService<IItemReader>().FindAsync(item.Id)));
    }

    [DatabaseFact]
    public async Task Without_contacts_there_are_no_group_prices()
    {
        var (_, admin) = await app.CompanyAsync("Ohne Kontakte");
        var day = new DateOnly(2026, 12, 22);
        var foil = await app.AsAsync(admin, async sp =>
        {
            var foil = await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Folie", SalesPrice = 15m });
            await sp.GetRequiredService<ItemPriceService>().AddAsync(foil.Id, new ItemPriceInput(1m, 12m, ItemsFactory.Dealer));
            return foil;
        });

        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Contacts));
        try
        {
            var line = await app.AsAsync(admin, sp => sp.GetRequiredService<IItemReader>().LineAsync(new ItemLineRequest(foil.Id, 1m, ItemsFactory.Dealer, day, PriceMode.Net)));
            Assert.Equal(15m, line!.UnitPrice);
            var refused = await app.AsAsync(admin, sp => Assert.ThrowsAsync<BizException>(() =>
                sp.GetRequiredService<ItemPriceService>().AddAsync(foil.Id, new ItemPriceInput(1m, 11m, ItemsFactory.Dealer))));
            Assert.Equal("unknown_price_group", refused.Code);
        }
        finally
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Contacts, withRequirements: false));
        }
    }
}
