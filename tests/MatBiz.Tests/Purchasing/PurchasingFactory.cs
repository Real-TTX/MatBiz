using System.Collections.Concurrent;
using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tax;
using MatBiz.Items.Business;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Purchasing.Business;
using MatBiz.Purchasing.Data;
using MatBiz.Stock.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>The app of the tests of purchasing (W-03): the module as it ships, with the real contacts, items and stock.</summary>
public sealed class PurchasingFactory : BizFactory
{
    /// <summary>The API of the module.</summary>
    public const string Api = "/api/apps/v1/purchasing/";

    public PurchasingFactory()
        : base(services =>
        {
            services.AddSingleton<PeriodProbe>();
            services.AddScoped<IPeriodLocks>(sp => new TestPeriodLocks(sp.GetRequiredService<PeriodProbe>(), sp.GetRequiredService<IBizHost>()));
        })
    {
    }

    /// <summary>The last closed day of a company.</summary>
    public ConcurrentDictionary<long, DateOnly> Locks => Services.GetRequiredService<PeriodProbe>().Until;

    /// <summary>A company of its own with every core module on, and an administrator of it.</summary>
    public async Task<(TestCompany Company, BizActor Admin)> CompanyAsync(string name = "Einkauf")
    {
        var company = await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6]);
        return (company, TestActors.Admin(company.Id));
    }

    /// <summary>A supplier with an address and an e-mail.</summary>
    public Task<ContactDto> SupplierAsync(BizActor actor, string name = "HiFi-Versand") => AsAsync(actor, sp => sp.GetRequiredService<ContactService>().CreateAsync(new ContactInput
    {
        Kind = ContactKind.Company, Name = name, IsSupplier = true, Street = "Landsberger Str. 101", PostalCode = "80339", City = "Muenchen", Country = "DE", Email = "orders@supplier.example",
    }));

    /// <summary>Goods the stock counts; their sales price is one nobody mistakes for a purchase price.</summary>
    public Task<ItemDto> ItemAsync(BizActor actor, string name = "Lautsprecher", decimal? purchase = null) =>
        AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name, SalesPrice = 999m, PurchasePrice = purchase, TracksStock = true }));

    /// <summary>Runs <paramref name="action"/> with the conditions as <paramref name="actor"/>.</summary>
    public Task<T> ConditionsAsync<T>(BizActor actor, Func<ConditionService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ConditionService>()));

    /// <summary>Runs <paramref name="action"/> with the goods receipts as <paramref name="actor"/>.</summary>
    public Task<T> ReceiptsAsync<T>(BizActor actor, Func<ReceiptService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ReceiptService>()));

    /// <summary>Runs <paramref name="action"/> with the proposal as <paramref name="actor"/>.</summary>
    public Task<T> ReorderAsync<T>(BizActor actor, Func<ReorderService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ReorderService>()));

    /// <summary>Runs <paramref name="action"/> with the documents as <paramref name="actor"/>.</summary>
    public Task<T> DocsAsync<T>(BizActor actor, Func<IDocuments, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<IDocuments>()));

    /// <summary>What an item costs at a supplier.</summary>
    public Task<SupplierConditionDto> ConditionAsync(BizActor actor, ContactDto supplier, ItemDto item, decimal price, bool preferred = false, decimal least = 1m, int days = 0, string? sku = null, string? currency = null) =>
        ConditionsAsync(actor, c => c.SaveAsync(new SupplierConditionInput
        {
            SupplierId = supplier.Id, ItemId = item.Id, Price = price, IsPreferred = preferred, MinQuantity = least, LeadTimeDays = days, SupplierSku = sku, Currency = currency,
        }));

    /// <summary>A draft of an order at the supplier's prices, as the editor makes it.</summary>
    public Task<DocumentDto> DraftAsync(BizActor actor, ContactDto supplier, params (ItemDto Item, decimal Quantity)[] lines) => DraftAsync(actor, supplier, input => input, lines);

    /// <summary>A draft of an order that <paramref name="change"/> changes before its lines are resolved.</summary>
    public Task<DocumentDto> DraftAsync(BizActor actor, ContactDto supplier, Func<DocumentInput, DocumentInput> change, params (ItemDto Item, decimal Quantity)[] lines) => AsAsync(actor, async sp =>
    {
        var editor = sp.GetRequiredService<IDocumentEditor>();
        var input = change(await editor.PrepareAsync(PurchasingDocuments.Order, new PrepareInput(supplier.Id), sp.GetRequiredService<PurchasingDefaults>().Order));
        var resolved = new List<DocumentLineInput>();
        foreach (var (item, quantity) in lines)
        {
            resolved.Add(await editor.ResolveLineAsync(PurchasingDocuments.Order, input, item.Id, quantity));
        }

        return await sp.GetRequiredService<IDocuments>().CreateAsync(PurchasingDocuments.Order, input with { Lines = resolved });
    });

    /// <summary>An order that is placed.</summary>
    public async Task<DocumentDto> PlacedAsync(BizActor actor, ContactDto supplier, params (ItemDto Item, decimal Quantity)[] lines) =>
        await ActAsync(actor, await DraftAsync(actor, supplier, lines), PurchaseOrderActions.Place);

    /// <summary>Takes <paramref name="action"/> with the revision of <paramref name="document"/>.</summary>
    public Task<DocumentDto> ActAsync(BizActor actor, DocumentDto document, string action, string? reason = null) =>
        DocsAsync(actor, d => d.TransitionAsync(document.Id, action, document.Revision, reason));

    /// <summary>Books in <paramref name="quantities"/> of the lines of <paramref name="order"/>; without any everything that is open.</summary>
    public Task<ReceiptDto> ReceiveAsync(BizActor actor, DocumentDto order, params decimal[] quantities) =>
        ReceiptsAsync(actor, r => r.ReceiveAsync(order.Id, quantities.Length == 0 ? null : new ReceiptInput { Lines = [.. quantities.Select((q, i) => new ReceiptLineInput(order.Lines[i].Id, q))] }));

    /// <summary>What is open of every line of the order.</summary>
    public async Task<decimal[]> OpenAsync(BizActor actor, Guid order) => [.. (await ReceiptsAsync(actor, r => r.OpenAsync(order)))!.Lines.Select(l => l.Open)];

    /// <summary>The state of a document now.</summary>
    public async Task<string> StateAsync(BizActor actor, Guid id) => (await DocsAsync(actor, d => d.GetAsync(id)))!.State;

    /// <summary>The stock of an item.</summary>
    public async Task<StockLevelDto> LevelAsync(BizActor actor, Guid item) =>
        await AsAsync(actor, sp => sp.GetRequiredService<StockService>().LevelAsync(item)) ?? throw new InvalidOperationException("The stock does not count the item.");

    /// <summary>Books goods in by hand and sets the levels.</summary>
    public Task LevelsAsync(BizActor actor, ItemDto item, decimal onHand, decimal level, decimal? target = null) => AsAsync(actor, async sp =>
    {
        var stock = sp.GetRequiredService<StockService>();
        if (onHand != 0m)
        {
            await stock.BookAsync(new BookingInput { ItemId = item.Id, Quantity = onHand });
        }

        await stock.SetReorderLevelAsync(item.Id, new ReorderInput { ReorderLevel = level, TargetLevel = target });
    });

    /// <summary>Delivers every event that waits.</summary>
    public async Task DispatchAsync()
    {
        while (await Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync() > 0)
        {
        }
    }

    /// <summary>The event <paramref name="type"/> of a goods receipt as the handlers get it.</summary>
    public async Task<EventEnvelope> EnvelopeAsync(TestCompany company, string type, Guid receipt)
    {
        ArgumentNullException.ThrowIfNull(company);
        var message = (await AsAsync(TestActors.Admin(company.Id), async sp =>
                await sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company.Id && m.Type == type).OrderBy(m => m.Id).ToListAsync()))
            .Last(m => m.Payload.Contains(receipt.ToString("D"), StringComparison.Ordinal));
        return EventDispatcher.ToEnvelope(message, ModuleIds.Purchasing, company.AppId, null);
    }

    /// <summary>Delivers an event of a goods receipt to the stock once more, as the dispatcher does.</summary>
    public Task DeliverAsync(TestCompany company, EventEnvelope envelope) =>
        AsAsync(TestActors.System(company?.Id ?? throw new ArgumentNullException(nameof(company))), sp => sp.GetRequiredService<GoodsReceiptHandler>().HandleAsync(envelope, CancellationToken.None));

    /// <summary>Looks into the tables of the module.</summary>
    internal Task<T> DbAsync<T>(long company, Func<PurchasingDbContext, Task<T>> read) => AsAsync(TestActors.Admin(company), sp => read(sp.GetRequiredService<PurchasingDbContext>()));

    /// <summary>Stores a setting of a module.</summary>
    public async Task SetAsync(long company, string module, string key, string? value) => Assert.Empty((await TrySetAsync(company, module, key, value)).Errors);

    /// <summary>Stores a setting of a module, or says what is wrong with the value.</summary>
    public Task<SettingsSaveResult> TrySetAsync(long company, string module, string key, string? value) => AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(module, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [key] = value })));

    /// <summary>The payload of an event as text.</summary>
    public static string TextOf(EventEnvelope envelope) => JsonSerializer.Serialize(envelope?.Data ?? throw new ArgumentNullException(nameof(envelope)));
}

/// <summary>The test classes that share one <see cref="PurchasingFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class PurchasingCollection : ICollectionFixture<PurchasingFactory>
{
    public const string Name = "purchasing";
}
