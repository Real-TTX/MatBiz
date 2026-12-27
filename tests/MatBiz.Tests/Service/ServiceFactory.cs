using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Service;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Service;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Service.Data;
using MatBiz.Stock.Business;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Service;

/// <summary>The app of the tests of the service (E-09): the module with the real contacts, items, stock and invoices; every test has a company of its own, on 15 June 2026.</summary>
public sealed class ServiceFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string ServiceApi = "/api/apps/v1/service/";

    private long _names;

    /// <summary>A company with the module on, and an administrator of it.</summary>
    public async Task<(long Company, BizActor Admin)> ServiceCompanyAsync(bool stock = false)
    {
        GoTo(Today);
        var company = await CompanyAsync("Service");
        var admin = TestActors.Admin(company);
        await SwitchAsync(company, ModuleIds.Service, true);
        await SwitchAsync(company, ModuleIds.Stock, stock);
        return (company, admin);
    }

    /// <summary>The clock at ten in the morning (UTC) of <paramref name="day"/>.</summary>
    public void GoTo(DateOnly day) => Clock.AdjustTime(new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));

    /// <summary>Switches a module on or off.</summary>
    public Task SwitchAsync(long company, string module, bool on) => AsAsync(TestActors.Admin(company), async sp =>
    {
        var switches = sp.GetRequiredService<ModuleSwitchService>();
        if (on)
        {
            await switches.EnableAsync(module, withRequirements: true);
        }
        else if (sp.GetRequiredService<IModules>().IsOn(module, company))
        {
            await switches.DisableAsync(module);
        }
    });

    public Task<T> AssetsAsync<T>(BizActor actor, Func<AssetService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<AssetService>()));

    public Task<T> OrdersAsync<T>(BizActor actor, Func<ServiceOrderService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ServiceOrderService>()));

    /// <summary>An installation at a new customer that was installed seven months ago and is maintained every six, so it is due; <paramref name="change"/> makes another one of it.</summary>
    public async Task<AssetDto> AssetAsync(BizActor actor, Func<AssetInput, AssetInput>? change = null)
    {
        var input = new AssetInput { Name = "Presse", ContactId = await CustomerAsync(actor), InstalledOn = Today.AddMonths(-7), IntervalMonths = 6 };
        return await AssetsAsync(actor, a => a.SaveAsync(change?.Invoke(input) ?? input));
    }

    /// <summary>An installation as it is stored now.</summary>
    public async Task<AssetDto> NowAsync(BizActor actor, AssetDto asset) => (await AssetsAsync(actor, a => a.FindAsync(asset.Id)))!;

    /// <summary>Plans the next maintenance of an installation.</summary>
    public async Task<ServiceOrderDto> PlanAsync(BizActor actor, AssetDto asset)
    {
        var order = await AssetsAsync(actor, a => a.PlanMaintenanceAsync(asset.Id));
        return (await OrdersAsync(actor, o => o.FindAsync(order)))!;
    }

    /// <summary>A repair for a new customer; <paramref name="change"/> makes another order of it.</summary>
    public async Task<ServiceOrderDto> OrderAsync(BizActor actor, Func<ServiceOrderInput, ServiceOrderInput>? change = null)
    {
        var input = new ServiceOrderInput { Title = "Pumpe undicht", ContactId = await CustomerAsync(actor) };
        return await OrdersAsync(actor, o => o.SaveAsync(change?.Invoke(input) ?? input));
    }

    /// <summary>An order as it is stored now.</summary>
    public async Task<ServiceOrderDto> NowAsync(BizActor actor, ServiceOrderDto order) => (await OrdersAsync(actor, o => o.FindAsync(order.Id)))!;

    /// <summary>Changes an order as it is stored now.</summary>
    public async Task<ServiceOrderDto> ChangeAsync(BizActor actor, ServiceOrderDto order, Func<ServiceOrderInput, ServiceOrderInput> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var o = await NowAsync(actor, order);
        var input = new ServiceOrderInput
        {
            Revision = o.Revision, Title = o.Title, Kind = o.Kind, Priority = o.Priority, ContactId = o.ContactId, AssetId = o.AssetId, TechnicianId = o.TechnicianId, ScheduledDate = o.ScheduledDate,
            Description = o.Description, Resolution = o.Resolution,
        };
        return await OrdersAsync(actor, s => s.SaveAsync(change(input), o.Id));
    }

    public Task<ServiceOrderDto> HoursAsync(BizActor actor, ServiceOrderDto order, decimal hours, decimal? price = 80m, string? text = null) =>
        OrdersAsync(actor, o => o.AddItemAsync(order.Id, new ServiceOrderItemInput { Kind = ServiceItemKind.Labor, Quantity = hours, UnitPrice = price, Description = text }));

    public Task<ServiceOrderDto> MaterialAsync(BizActor actor, ServiceOrderDto order, decimal quantity, decimal? price, string? text = null, Guid? item = null) =>
        OrdersAsync(actor, o => o.AddItemAsync(order.Id, new ServiceOrderItemInput { Kind = ServiceItemKind.Material, Quantity = quantity, UnitPrice = price, Description = text, ItemId = item }));

    public Task<ServiceOrderDto> StatusAsync(BizActor actor, ServiceOrderDto order, ServiceOrderStatus status, string? resolution = null) =>
        OrdersAsync(actor, o => o.SetStatusAsync(order.Id, status, resolution));

    /// <summary>A done order for a new customer with 2.5 hours at 80.00.</summary>
    public async Task<ServiceOrderDto> DoneAsync(BizActor actor)
    {
        var order = await OrderAsync(actor);
        await HoursAsync(actor, order, 2.5m, text: "Dichtung getauscht");
        return await StatusAsync(actor, order, ServiceOrderStatus.Done, "Dichtung getauscht");
    }

    public Task<ServiceBillingDto> BillAsync(BizActor actor, ServiceOrderDto order) => AsAsync(actor, sp => sp.GetRequiredService<ServiceBillingService>().BillAsync(order.Id));

    /// <summary>How many invoices the company has, drafts too.</summary>
    public async Task<int> InvoiceCountAsync(BizActor actor) =>
        (await DocsAsync(actor, d => d.ListAsync(new DocumentQuery(InvoicingDocuments.Invoice, Page: new PageQuery(1, 100))))).Items.Count;

    /// <summary>Deletes a draft as it is stored now.</summary>
    public async Task DeleteDraftAsync(BizActor actor, Guid invoice)
    {
        var draft = await GetAsync(actor, invoice);
        await AsAsync(actor, sp => sp.GetRequiredService<IDocuments>().DeleteDraftAsync(invoice, draft.Revision));
    }

    /// <summary>Goods the stock counts, with <paramref name="stock"/> of them there at 10.00; they are sold for 24.90.</summary>
    public async Task<ItemDto> GoodsAsync(BizActor actor, decimal stock)
    {
        var item = await AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(
            new ItemInput { Name = "Hydraulik\u00f6l " + Interlocked.Increment(ref _names), SalesPrice = 24.90m, TracksStock = true }));
        if (stock != 0m)
        {
            await AsAsync(actor, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput { ItemId = item.Id, Quantity = stock, UnitCost = 10m }));
        }

        return item;
    }

    /// <summary>What is there of an item, and what of it is held.</summary>
    public async Task<(decimal OnHand, decimal Reserved)> LevelAsync(BizActor actor, ItemDto item)
    {
        var level = (await AsAsync(actor, sp => sp.GetRequiredService<StockService>().LevelAsync(item.Id)))!;
        return (level.OnHand, level.Reserved);
    }

    /// <summary>The movements of an item the module made, the oldest first.</summary>
    public async Task<IReadOnlyList<decimal>> MovementsAsync(BizActor actor, ItemDto item) =>
    [
        .. (await AsAsync(actor, sp => sp.GetRequiredService<StockService>().MovementsAsync(ListRequest.Default, item.Id))).Items.Where(m => m.ReferenceType == ServiceNames.OrderRecord).Reverse()
            .Select(m => m.Quantity),
    ];

    /// <summary>Runs the hourly job of the module.</summary>
    internal Task JobAsync(long company) => AsAsync(TestActors.System(company), sp => ActivatorUtilities.CreateInstance<ServiceJob>(sp).RunAsync(CancellationToken.None));

    /// <summary>Hands out every event that waits, and those that follow from them.</summary>
    public Task DispatchAsync() => PaymentsFactory.DispatchAsync(this);

    /// <summary>Looks into the tables of the module.</summary>
    internal Task<T> DbAsync<T>(BizActor actor, Func<ServiceDbContext, Task<T>> read) => AsAsync(actor, sp => read(sp.GetRequiredService<ServiceDbContext>()));

    /// <summary>Stores settings of the module.</summary>
    public async Task ConfigureAsync(long company, params (string Key, string? Value)[] values) => Assert.Empty((await AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Service, SettingScope.Company, new SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))))).Errors);
}

/// <summary>The test classes that share one <see cref="ServiceFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class ServiceCollection : ICollectionFixture<ServiceFactory>
{
    public const string Name = "service";
}
