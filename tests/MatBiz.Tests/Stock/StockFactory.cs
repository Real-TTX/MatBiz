using System.Data.Common;
using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Stock;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Sales.Business;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Stock.Data;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Stock;

/// <summary>The app of the tests of the stock (W-01): the module as it ships, with the real contacts, items and orders.</summary>
public sealed class StockFactory : BizFactory
{
    public StockFactory()
        : this(new CommitWatch())
    {
    }

    private StockFactory(CommitWatch commits)
        : base(services => services.ConfigureDbContext<StockDbContext>(o => o.AddInterceptors(commits)))
    {
        Commits = commits;
    }

    /// <summary>Tells a test when a transaction of the stock was committed.</summary>
    internal CommitWatch Commits { get; }

    /// <summary>The API of the module.</summary>
    public const string Api = "/api/apps/v1/stock/";

    /// <summary>The rights of a person who works in the stock but may not see purchase prices.</summary>
    public static readonly string[] Staff = [ItemsModule.Read, StockModule.Read, StockModule.Book, StockModule.Manage, StockModule.Export, KernelRights.TransferExport];

    /// <summary>A company of its own with every core module on, and an administrator of it.</summary>
    public async Task<(TestCompany Company, BizActor Admin)> CompanyAsync(string name)
    {
        var company = await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6]);
        return (company, TestActors.Admin(company.Id));
    }

    /// <summary>Goods the stock counts.</summary>
    public Task<ItemDto> ItemAsync(BizActor actor, string name = "Lautsprecher", decimal? purchase = null, bool tracks = true) =>
        AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name, SalesPrice = 100m, PurchasePrice = purchase, TracksStock = tracks }));

    /// <summary>A service, which has no stock.</summary>
    public Task<ItemDto> ServiceAsync(BizActor actor, string name = "Montage") =>
        AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name, Kind = ItemKind.Service, SalesPrice = 65m }));

    /// <summary>Runs <paramref name="action"/> with the module's service as <paramref name="actor"/>.</summary>
    public Task<T> StockAsync<T>(BizActor actor, Func<StockService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<StockService>()));

    /// <summary>Runs <paramref name="action"/> with the locations as <paramref name="actor"/>.</summary>
    public Task<T> LocationsAsync<T>(BizActor actor, Func<LocationService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<LocationService>()));

    /// <summary>Runs <paramref name="action"/> with the stocktakes as <paramref name="actor"/>.</summary>
    public Task<T> StocktakesAsync<T>(BizActor actor, Func<StocktakeService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<StocktakeService>()));

    /// <summary>Books by hand.</summary>
    public Task<MovementDto> BookAsync(BizActor actor, Guid item, decimal quantity, decimal? cost = null, Guid? location = null) =>
        StockAsync(actor, s => s.BookAsync(new BookingInput { ItemId = item, Quantity = quantity, UnitCost = cost, LocationId = location }));

    /// <summary>The stock of an item.</summary>
    public async Task<StockLevelDto> LevelAsync(BizActor actor, Guid item) =>
        await StockAsync(actor, s => s.LevelAsync(item)) ?? throw new InvalidOperationException("The stock does not count the item.");

    /// <summary>A location beside the default one (which is made first when there is none).</summary>
    public Task<(LocationDto Main, LocationDto Other)> TwoLocationsAsync(BizActor actor, string code = "NORD", string name = "Lager Nord") => LocationsAsync(actor, async l =>
    {
        var main = await l.SaveAsync(new LocationInput { Code = LocationService.FirstCode, Name = "Hauptlager" });
        return (main, await l.SaveAsync(new LocationInput { Code = code, Name = name }));
    });

    /// <summary>An open order with <paramref name="lines"/> of items.</summary>
    public async Task<DocumentDto> OrderAsync(BizActor actor, params (ItemDto Item, decimal Quantity)[] lines)
    {
        var customer = await AsAsync(actor, sp => sp.GetRequiredService<ContactService>().CreateAsync(new ContactInput
        {
            Kind = ContactKind.Company, Name = "Marina", IsCustomer = true, Street = "Hafenstr. 1", PostalCode = "20457", City = "Hamburg", Country = "DE",
        }));
        return await AsAsync(actor, async sp =>
        {
            var input = await sp.GetRequiredService<IDocumentEditor>().PrepareAsync(SalesDocuments.Order, new PrepareInput(customer.Id), sp.GetRequiredService<SalesDefaults>().For(SalesDocuments.Order));
            return await sp.GetRequiredService<IDocuments>().CreateAsync(SalesDocuments.Order, input with
            {
                Lines = [.. lines.Select(l => new DocumentLineInput
                {
                    Name = l.Item.Name, ItemId = l.Item.Id, ItemNumber = l.Item.Number, Quantity = l.Quantity, UnitPrice = l.Item.SalesPrice ?? 0m, Unit = "Stk", RateClass = "standard",
                })],
            });
        });
    }

    /// <summary>Takes <paramref name="action"/> on an order.</summary>
    public Task<DocumentDto> ActAsync(BizActor actor, DocumentDto document, string action, string? reason = null) =>
        AsAsync(actor, sp => sp.GetRequiredService<IDocuments>().TransitionAsync(document.Id, action, document.Revision, reason));

    /// <summary>An order that is confirmed; its event is delivered.</summary>
    public async Task<DocumentDto> ConfirmedAsync(BizActor actor, params (ItemDto Item, decimal Quantity)[] lines)
    {
        var order = await ActAsync(actor, await OrderAsync(actor, lines), OrderActions.Confirm);
        await DispatchAsync();
        return order;
    }

    /// <summary>Delivers every event that waits.</summary>
    public async Task DispatchAsync()
    {
        while (await Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync() > 0)
        {
        }
    }

    /// <summary>The event <paramref name="type"/> of an order as the handlers get it.</summary>
    public async Task<EventEnvelope> EnvelopeAsync(TestCompany company, string type, Guid order)
    {
        ArgumentNullException.ThrowIfNull(company);
        var message = (await AsAsync(TestActors.Admin(company.Id), async sp =>
                await sp.GetRequiredService<Kernel.Data.KernelDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company.Id && m.Type == type).OrderBy(m => m.Id).ToListAsync()))
            .Last(m => m.Payload.Contains(order.ToString("D"), StringComparison.Ordinal));
        return EventDispatcher.ToEnvelope(message, ModuleIds.Sales, company.AppId, null);
    }

    /// <summary>Delivers <paramref name="envelope"/> to the stock once more, as the dispatcher does.</summary>
    public Task DeliverAsync(TestCompany company, EventEnvelope envelope) =>
        AsAsync(TestActors.System(company?.Id ?? throw new ArgumentNullException(nameof(company))), sp => sp.GetRequiredService<StockEventHandler>().HandleAsync(envelope, CancellationToken.None));

    /// <summary>Delivers an event of a delivery note to the stock once more, as the dispatcher does.</summary>
    public Task DeliverGoodsAsync(TestCompany company, EventEnvelope envelope) =>
        AsAsync(TestActors.System(company?.Id ?? throw new ArgumentNullException(nameof(company))), sp => sp.GetRequiredService<DeliveryHandler>().HandleAsync(envelope, CancellationToken.None));

    /// <summary>Completed orders take the goods out from now on (W-01), delivery notes nothing.</summary>
    public Task IssueOnOrderAsync(long company) => SetAsync(company, (StockModule.IssueOn, StockModule.IssueOnOrder));

    /// <summary>The events of the module in the outbox of <paramref name="company"/>, oldest first.</summary>
    public Task<List<(string Type, JsonElement Payload)>> EventsAsync(long company, string? type = null) => DbAsync(company, async db =>
        (await db.OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company && (type == null || m.Type == type)).OrderBy(m => m.Id).Select(m => new { m.Type, m.Payload }).ToListAsync())
        .Select(m => (m.Type, JsonSerializer.Deserialize<JsonElement>(m.Payload))).ToList());

    /// <summary>Looks into the tables of the module.</summary>
    internal Task<T> DbAsync<T>(long company, Func<StockDbContext, Task<T>> read) => AsAsync(TestActors.Admin(company), sp => read(sp.GetRequiredService<StockDbContext>()));

    /// <summary>Stores settings of the module.</summary>
    public Task SetAsync(long company, params (string Key, string? Value)[] values) => AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Stock, SettingScope.Company, new SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))));

    /// <summary>The refusal of <paramref name="action"/>, with its code.</summary>
    public static async Task<BizException> RefusedAsync(string code, Func<Task> action)
    {
        var refusal = await Assert.ThrowsAnyAsync<BizException>(action);
        Assert.Equal(code, refusal.Code);
        return refusal;
    }
}

/// <summary>Calls a test once, right after the next commit of the stock and before its caller goes on: the moment a client gives up.</summary>
internal sealed class CommitWatch : DbTransactionInterceptor
{
    private Action? _next;

    /// <summary>Calls <paramref name="action"/> after the next commit.</summary>
    public void Next(Action action) => _next = action;

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Interlocked.Exchange(ref _next, null)?.Invoke();
        return Task.CompletedTask;
    }
}

/// <summary>The test classes that share one <see cref="StockFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class StockCollection : ICollectionFixture<StockFactory>
{
    public const string Name = "stock";
}
