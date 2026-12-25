using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Items.Business;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Production.Business;
using MatBiz.Production.Data;
using MatBiz.Stock.Business;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Production;

/// <summary>The app of the tests of the production (E-08): the module as it ships, with the real items, stock and numbers.</summary>
public sealed class ProductionFactory : BizFactory
{
    /// <summary>The API of the module.</summary>
    public const string Api = "/api/apps/v1/production/";

    private long _names;

    /// <summary>A company of its own with the module on, and an administrator of it.</summary>
    public async Task<(TestCompany Company, BizActor Admin)> CompanyAsync(bool tracking = false)
    {
        var company = await CreateCompanyAsync("Werkstatt " + Guid.NewGuid().ToString("N")[..6]);
        var admin = TestActors.Admin(company.Id);
        await EnableAsync(admin);
        if (tracking)
        {
            await EnableAsync(admin, ModuleIds.Tracking);
        }

        return (company, admin);
    }

    public Task EnableAsync(BizActor admin, string module = ModuleIds.Production) => AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(module, withRequirements: true));

    /// <summary>Goods the stock counts, with <paramref name="stock"/> of them there at <paramref name="cost"/>.</summary>
    public async Task<ItemDto> ItemAsync(BizActor actor, string name, decimal stock = 0m, decimal? cost = null, TrackingMode mode = TrackingMode.None, params JsonElement[] numbers)
    {
        var item = await AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name + " " + Interlocked.Increment(ref _names), SalesPrice = 100m, TracksStock = true }));
        if (mode != TrackingMode.None)
        {
            await AsAsync(actor, sp => sp.GetRequiredService<TrackingSetupService>().SetAsync(item.Id, new TrackingSetupInput(mode)));
        }

        if (stock != 0m)
        {
            await BookAsync(actor, item, stock, cost, numbers.Length == 0 ? null : numbers[0]);
        }

        return item;
    }

    public Task<ItemDto> ServiceAsync(BizActor actor) =>
        AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Montage", Kind = ItemKind.Service, SalesPrice = 65m }));

    /// <summary>Books by hand.</summary>
    public Task<MovementDto> BookAsync(BizActor actor, ItemDto item, decimal quantity, decimal? cost = null, JsonElement? numbers = null) => AsAsync(actor, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput
    {
        ItemId = item.Id, Quantity = quantity, UnitCost = cost, Extensions = numbers is { } data ? Numbered(data) : null,
    }));

    /// <summary>The numbers of a line, as a client sends them.</summary>
    public static Dictionary<string, JsonElement> Numbered(JsonElement data) => new() { [TrackingNames.Numbers] = data };

    /// <summary>The numbers of a component.</summary>
    public static CompleteComponentInput Part(ItemDto item, JsonElement data) => new(item.Id, Numbered(data));

    /// <summary>What is there of an item.</summary>
    public async Task<StockLevelDto> LevelAsync(BizActor actor, ItemDto item) => (await AsAsync(actor, sp => sp.GetRequiredService<StockService>().LevelAsync(item.Id)))!;

    /// <summary>The movements of an item the production made.</summary>
    public async Task<IReadOnlyList<decimal>> MovementsAsync(BizActor actor, ItemDto item) =>
        [.. (await AsAsync(actor, sp => sp.GetRequiredService<StockService>().MovementsAsync(ListRequest.Default, item.Id))).Items.Where(m => m.ReferenceType == ProductionNames.OrderRecord).Select(m => m.Quantity)];

    public Task<T> OrdersAsync<T>(BizActor actor, Func<ProductionOrderService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ProductionOrderService>()));

    public Task<T> BomsAsync<T>(BizActor actor, Func<BomService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<BomService>()));

    /// <summary>The bill of <paramref name="made"/>.</summary>
    public Task<BomDto> BomAsync(BizActor actor, ItemDto made, params (ItemDto Item, decimal Quantity)[] parts) =>
        BomsAsync(actor, b => b.SaveAsync(made.Id, new BomInput { Lines = [.. parts.Select(p => new BomLineInput(p.Item.Id, p.Quantity))] }));

    public Task<ProductionOrderDto> PlannedAsync(BizActor actor, ItemDto made, decimal quantity) => OrdersAsync(actor, o => o.CreateAsync(new ProductionOrderInput { ItemId = made.Id, Quantity = quantity }));

    /// <summary>An order somebody works on.</summary>
    public async Task<ProductionOrderDto> StartedAsync(BizActor actor, ItemDto made, decimal quantity)
    {
        var order = await PlannedAsync(actor, made, quantity);
        return await OrdersAsync(actor, o => o.StartAsync(order.Id, order.Revision));
    }

    public Task<ProductionOrderDto> CompleteAsync(BizActor actor, ProductionOrderDto order, CompleteInput? input = null) =>
        OrdersAsync(actor, o => o.CompleteAsync(order.Id, input ?? new CompleteInput()));

    public async Task<ProductionOrderDto> NowAsync(BizActor actor, ProductionOrderDto order) => (await OrdersAsync(actor, o => o.FindAsync(order.Id)))!;

    /// <summary>Lets the stock follow an order once more, as its event does.</summary>
    public Task SyncAsync(TestCompany company, ProductionOrderDto order) =>
        AsAsync(TestActors.System(company?.Id), sp => sp.GetRequiredService<ProductionStock>().SyncAsync(order.Id, CancellationToken.None));

    public Task CatchUpAsync(TestCompany company) => AsAsync(TestActors.System(company?.Id), sp => sp.GetRequiredService<ProductionStock>().CatchUpAsync(CancellationToken.None));

    /// <summary>Delivers every event that waits.</summary>
    public async Task DispatchAsync()
    {
        while (await Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync() > 0)
        {
        }
    }

    /// <summary>Stores a setting of the module.</summary>
    public async Task SetAsync(BizActor admin, string key, bool on) => Assert.Empty((await AsAsync(admin, sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Production, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [key] = on ? "true" : "false" })))).Errors);

    /// <summary>Looks into the tables of the module.</summary>
    internal Task<T> DbAsync<T>(BizActor actor, Func<ProductionDbContext, Task<T>> read) => AsAsync(actor, sp => read(sp.GetRequiredService<ProductionDbContext>()));
}

/// <summary>The test classes that share one <see cref="ProductionFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class ProductionCollection : ICollectionFixture<ProductionFactory>
{
    public const string Name = "production";
}
