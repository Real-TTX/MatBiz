using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Documents;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Purchasing.Business;
using MatBiz.Sales.Business;
using MatBiz.Stock.Business;
using MatBiz.Stock.Data;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using MatBiz.Tracking.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Tracking;

/// <summary>The app of the tests of serial numbers and batches (E-02): the module as it ships, with the real purchasing, sales, invoices and stock.</summary>
public sealed class TrackingFactory : BizFactory
{
    /// <summary>The API of the module.</summary>
    public const string Api = "/api/apps/v1/tracking/";

    private long _names;

    /// <summary>A company of its own with the module on, and an administrator of it.</summary>
    public async Task<(TestCompany Company, BizActor Admin)> CompanyAsync(string name = "Serien")
    {
        var company = await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6]);
        var admin = TestActors.Admin(company.Id);
        await EnableAsync(admin);
        return (company, admin);
    }

    /// <summary>Switches the module on, with what it needs.</summary>
    public Task EnableAsync(BizActor admin) => AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Tracking, withRequirements: true));

    /// <summary>Goods the stock counts, tracked by <paramref name="mode"/>.</summary>
    public async Task<ItemDto> ItemAsync(BizActor actor, TrackingMode mode, bool bestBefore = false, string? name = null)
    {
        var item = await AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput
        {
            Name = name ?? (mode == TrackingMode.Serial ? "Verstaerker " : "Kontaktreiniger ") + Interlocked.Increment(ref _names), SalesPrice = 100m, TracksStock = true,
        }));
        if (mode != TrackingMode.None)
        {
            await SetupAsync(actor, item.Id, new TrackingSetupInput(mode, bestBefore));
        }

        return item;
    }

    public Task<TrackingSetupDto> SetupAsync(BizActor actor, Guid item, TrackingSetupInput input) => AsAsync(actor, sp => sp.GetRequiredService<TrackingSetupService>().SetAsync(item, input));

    public Task<T> BatchesAsync<T>(BizActor actor, Func<BatchService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<BatchService>()));

    public Task<T> SerialsAsync<T>(BizActor actor, Func<SerialService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<SerialService>()));

    public Task<T> TraceAsync<T>(BizActor actor, Func<TraceService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<TraceService>()));

    public Task<T> AssignmentsAsync<T>(BizActor actor, Func<AssignmentService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<AssignmentService>()));

    public Task<T> DocsAsync<T>(BizActor actor, Func<IDocuments, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<IDocuments>()));

    /// <summary>The batch of an item by its number.</summary>
    public async Task<BatchDto> BatchAsync(BizActor actor, ItemDto item, string number)
    {
        ArgumentNullException.ThrowIfNull(item);
        var id = await DbAsync(actor, db => db.Batch.Where(b => b.ItemAppId == item.Id && b.Number == number).Select(b => b.AppId).SingleAsync());
        return (await BatchesAsync(actor, b => b.GetAsync(id)))!;
    }

    /// <summary>A serial number of an item.</summary>
    public async Task<SerialDto> SerialAsync(BizActor actor, ItemDto item, string number) => Assert.Single(await SerialsAsync(actor, s => s.FindAsync(number, item?.Id)));

    /// <summary>What waits of an item.</summary>
    public async Task<IReadOnlyList<OpenAssignmentDto>> OpenAsync(BizActor actor, ItemDto item) => (await AssignmentsAsync(actor, a => a.OpenAsync(item?.Id))).Items;

    // ------------------------------------------------------------------------------------------------------------- the numbers of a line

    /// <summary>Serial numbers as the page of a line keeps them.</summary>
    public static JsonElement Serials(params string[] numbers) => JsonSerializer.SerializeToElement(new { serials = string.Join('\n', numbers) });

    /// <summary>Batches as a client sends them.</summary>
    public static JsonElement Batches(params (string Number, decimal? Quantity, DateOnly? BestBefore)[] parts) =>
        JsonSerializer.SerializeToElement(new { batches = parts.Select(p => new { number = p.Number, quantity = p.Quantity, bestBefore = p.BestBefore }) }, BizJson.Options);

    /// <summary>One batch for the whole line.</summary>
    public static JsonElement Batch(string number, DateOnly? bestBefore = null) => Batches((number, null, bestBefore));

    /// <summary>A draft with <paramref name="numbers"/> at its item lines, in their order.</summary>
    public async Task<DocumentDto> NumberedAsync(BizActor actor, Guid draft, params JsonElement?[] numbers)
    {
        var document = (await DocsAsync(actor, d => d.GetAsync(draft)))!;
        var input = DocumentInputs.From(document);
        var at = 0;
        var lines = input.Lines.Select(l => l.Kind == DocumentLineKind.Item && at < numbers.Length && numbers[at++] is { } data
            ? l with { Extensions = new Dictionary<string, JsonElement> { [TrackingNames.Numbers] = data } }
            : l).ToList();
        return await DocsAsync(actor, d => d.UpdateAsync(draft, input with { Lines = lines }, document.Revision));
    }

    /// <summary>The fields of a line, as a page draws them.</summary>
    public Task<IReadOnlyList<LineFieldDto>> FieldsAsync(BizActor actor, LineContext line, JsonElement? data = null) =>
        AsAsync(actor, sp => ActivatorUtilities.CreateInstance<TrackingLineExtension>(sp).FieldsAsync(line, data, CancellationToken.None));

    // ------------------------------------------------------------------------------------------------------------- goods

    public Task<ContactDto> SupplierAsync(BizActor actor, string name = "HiFi-Versand") => ContactAsync(actor, name, supplier: true);

    public Task<ContactDto> CustomerAsync(BizActor actor, string name = "Marina") => ContactAsync(actor, name, supplier: false);

    private Task<ContactDto> ContactAsync(BizActor actor, string name, bool supplier) => AsAsync(actor, sp => sp.GetRequiredService<ContactService>().CreateAsync(new ContactInput
    {
        Kind = ContactKind.Company, Name = name, IsSupplier = supplier, IsCustomer = !supplier, Street = "Hafenstr. 1", PostalCode = "20457", City = "Hamburg", Country = "DE",
    }));

    /// <summary>An order at a supplier that is placed.</summary>
    public async Task<DocumentDto> PlacedAsync(BizActor actor, ContactDto supplier, params (ItemDto Item, decimal Quantity)[] lines)
    {
        var draft = await AsAsync(actor, async sp =>
        {
            var input = await sp.GetRequiredService<IDocumentEditor>().PrepareAsync(PurchasingDocuments.Order, new PrepareInput(supplier.Id), sp.GetRequiredService<PurchasingDefaults>().Order);
            return await sp.GetRequiredService<IDocuments>().CreateAsync(PurchasingDocuments.Order, input with { Lines = Lines(lines, 40m) });
        });
        return await DocsAsync(actor, d => d.TransitionAsync(draft.Id, PurchaseOrderActions.Place, draft.Revision));
    }

    /// <summary>A draft of a goods receipt for everything open of a new order.</summary>
    public async Task<DocumentDto> ArrivingAsync(BizActor actor, params (ItemDto Item, decimal Quantity)[] lines)
    {
        var order = await PlacedAsync(actor, await SupplierAsync(actor), lines);
        var draft = await AsAsync(actor, sp => sp.GetRequiredService<ReceiptService>().CreateDraftAsync(order.Id));
        return (await DocsAsync(actor, d => d.GetAsync(draft.Id)))!;
    }

    /// <summary>Goods that came in with a goods receipt that names their numbers; its event is delivered.</summary>
    public async Task<DocumentDto> ReceiveAsync(BizActor actor, ItemDto item, decimal quantity, JsonElement numbers)
    {
        var receipt = await BookReceiptAsync(actor, await NumberedAsync(actor, (await ArrivingAsync(actor, (item, quantity))).Id, numbers));
        await DispatchAsync();
        return receipt;
    }

    public Task<DocumentDto> BookReceiptAsync(BizActor actor, DocumentDto draft) => DocsAsync(actor, d => d.TransitionAsync(draft.Id, ReceiptActions.Book, draft.Revision));

    /// <summary>A confirmed order.</summary>
    public async Task<DocumentDto> OrderAsync(BizActor actor, ContactDto customer, params (ItemDto Item, decimal Quantity)[] lines)
    {
        var draft = await AsAsync(actor, async sp =>
        {
            var input = await sp.GetRequiredService<IDocumentEditor>().PrepareAsync(SalesDocuments.Order, new PrepareInput(customer.Id), sp.GetRequiredService<SalesDefaults>().For(SalesDocuments.Order));
            return await sp.GetRequiredService<IDocuments>().CreateAsync(SalesDocuments.Order, input with { Lines = Lines(lines, 100m) });
        });
        return await DocsAsync(actor, d => d.TransitionAsync(draft.Id, OrderActions.Confirm, draft.Revision));
    }

    private static List<DocumentLineInput> Lines((ItemDto Item, decimal Quantity)[] lines, decimal price) =>
    [
        .. lines.Select(l => new DocumentLineInput
        {
            Name = l.Item.Name, ItemId = l.Item.Id, ItemNumber = l.Item.Number, Quantity = l.Quantity, UnitPrice = price, Unit = "Stk", RateClass = "standard",
        }),
    ];

    /// <summary>A draft of a delivery note over everything of a new order.</summary>
    public async Task<DocumentDto> PackedAsync(BizActor actor, ContactDto? customer, params (ItemDto Item, decimal Quantity)[] lines)
    {
        var order = await OrderAsync(actor, customer ?? await CustomerAsync(actor), lines);
        return await this.NowAsync(actor, (await this.PackAsync(actor, order)).Id);
    }

    /// <summary>A delivery note that is issued with its numbers; its event is delivered.</summary>
    public async Task<DocumentDto> ShipAsync(BizActor actor, ItemDto item, decimal quantity, JsonElement numbers, ContactDto? customer = null)
    {
        var delivery = await IssueAsync(actor, await NumberedAsync(actor, (await PackedAsync(actor, customer, (item, quantity))).Id, numbers));
        await DispatchAsync();
        return delivery;
    }

    public Task<DocumentDto> IssueAsync(BizActor actor, DocumentDto draft) => DocsAsync(actor, d => d.TransitionAsync(draft.Id, DeliveryActions.Issue, draft.Revision));

    /// <summary>Books by hand, with numbers or without.</summary>
    public Task<MovementDto> BookAsync(BizActor actor, ItemDto item, decimal quantity, JsonElement? numbers = null, Guid? location = null) => AsAsync(actor, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput
    {
        ItemId = item.Id, Quantity = quantity, LocationId = location, Extensions = numbers is { } data ? new Dictionary<string, JsonElement> { [TrackingNames.Numbers] = data } : null,
    }));

    /// <summary>The default location and another one.</summary>
    public Task<(LocationDto Main, LocationDto Other)> TwoLocationsAsync(BizActor actor) => AsAsync(actor, async sp =>
    {
        var locations = sp.GetRequiredService<LocationService>();
        var main = await locations.SaveAsync(new LocationInput { Code = LocationService.FirstCode, Name = "Hauptlager" });
        return (main, await locations.SaveAsync(new LocationInput { Code = "NORD", Name = "Lager Nord" }));
    });

    public Task TransferAsync(BizActor actor, ItemDto item, decimal quantity, LocationDto from, LocationDto to) => AsAsync(actor, sp =>
        sp.GetRequiredService<StockService>().TransferAsync(new TransferInput { ItemId = item.Id, Quantity = quantity, FromLocationId = from.Id, ToLocationId = to.Id }));

    // ------------------------------------------------------------------------------------------------------------- events, settings, tables

    /// <summary>Delivers every event that waits.</summary>
    public async Task DispatchAsync()
    {
        while (await Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync() > 0)
        {
        }
    }

    /// <summary>The events of movements of an item as the handlers get them, oldest first.</summary>
    public async Task<IReadOnlyList<EventEnvelope>> MovementsAsync(TestCompany company, ItemDto item)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(item);
        var messages = await AsAsync(TestActors.Admin(company.Id), async sp =>
            await sp.GetRequiredService<StockDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company.Id && m.Type == StockEvents.MovementBooked).OrderBy(m => m.Id).ToListAsync());
        return [.. messages.Where(m => m.Payload.Contains(item.Id.ToString("D"), StringComparison.Ordinal)).Select(m => EventDispatcher.ToEnvelope(m, ModuleIds.Stock, company.AppId, null))];
    }

    /// <summary>The events of <paramref name="type"/> the module told, oldest first.</summary>
    public Task<List<T>> EventsAsync<T>(long company, string type) => DbAsync(TestActors.Admin(company), async db =>
        (await db.OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company && m.Type == type).OrderBy(m => m.Id).Select(m => m.Payload).ToListAsync())
        .Select(p => JsonSerializer.Deserialize<T>(p, BizJson.Options)!).ToList());

    /// <summary>The company says everything an invoice needs.</summary>
    public Task InvoicesAsync(BizActor admin) => AsAsync(admin, async sp =>
    {
        var companies = sp.GetRequiredService<CompanyService>();
        var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
        await companies.SaveAsync(master!.Id, master.ToInput() with
        {
            Street = "Speicherstrasse 12", PostalCode = "20457", City = "Hamburg", Country = "DE", Currency = "EUR", ContactName = "Mara Klang", ContactPhone = "+49 40 5550142",
            ContactEmail = "rechnung@klang.example", VatId = "DE123456789", TaxNumber = "37/123/45678",
        }, master.Revision);
        await companies.SaveBankAccountAsync(new BankAccountInput(null, "Hausbank", "Bank", "DE89 3704 0044 0532 0130 00", null, null, true), null);
        return 0;
    });

    /// <summary>Delivers an event of the stock once more, as the dispatcher does.</summary>
    public Task DeliverAsync(TestCompany company, EventEnvelope envelope) =>
        AsAsync(TestActors.System(company?.Id ?? throw new ArgumentNullException(nameof(company))), sp => sp.GetRequiredService<MovementHandler>().HandleAsync(envelope, CancellationToken.None));

    /// <summary>Stores a setting of a module.</summary>
    public async Task SetAsync(long company, string key, string? value, string module = ModuleIds.Tracking) => Assert.Empty((await AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(module, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [key] = value })))).Errors);

    /// <summary>Looks into the tables of the module.</summary>
    internal Task<T> DbAsync<T>(BizActor actor, Func<TrackingDbContext, Task<T>> read) => AsAsync(actor, sp => read(sp.GetRequiredService<TrackingDbContext>()));

    /// <summary>
    /// What must hold after everything: at each location what is known by number and what waits give the stock, the entries of every movement give its quantity, and the
    /// numbers in stock are those the entries say.
    /// </summary>
    public async Task AgreesAsync(BizActor actor, ItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        await DispatchAsync();
        var stock = (await AsAsync(actor, sp => sp.GetRequiredService<StockService>().LevelAsync(item.Id)))!;
        var movements = (await AsAsync(actor, sp => sp.GetRequiredService<IStockJournal>().AfterAsync(item.Id, 0, 10_000))).ToDictionary(m => m.MovementId, m => m.Quantity);
        await DbAsync(actor, async db =>
        {
            var mode = await db.ItemTracking.Where(t => t.ItemAppId == item.Id).Select(t => t.Mode).SingleAsync();
            var entries = await db.TrackingEntry.AsNoTracking().Where(t => t.ItemAppId == item.Id && t.ReplacedById == null).ToListAsync();
            var known = mode == TrackingMode.Serial
                ? await db.Serial.Where(s => s.ItemAppId == item.Id && s.Status == SerialStatus.InStock).GroupBy(s => s.LocationAppId!.Value).Select(g => new { g.Key, Sum = (decimal)g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Sum)
                : await db.BatchLevel.Where(l => l.Batch.ItemAppId == item.Id).GroupBy(l => l.LocationAppId).Select(g => new { g.Key, Sum = g.Sum(l => l.Quantity) }).ToDictionaryAsync(g => g.Key, g => g.Sum);
            var waiting = entries.Where(t => t.State is TrackingEntryState.Open or TrackingEntryState.Conflict).GroupBy(t => t.LocationAppId).ToDictionary(g => g.Key, g => g.Sum(t => t.Quantity));
            foreach (var place in stock.Locations)
            {
                Assert.Equal(place.OnHand, known.GetValueOrDefault(place.LocationId) + waiting.GetValueOrDefault(place.LocationId));
            }

            Assert.Equal(stock.OnHand, known.Values.Sum() + waiting.Values.Sum());
            foreach (var movement in entries.GroupBy(t => t.MovementAppId))
            {
                Assert.Equal(movements[movement.Key], movement.Sum(t => t.Quantity));
            }

            if (mode == TrackingMode.Serial)
            {
                var status = await db.Serial.Where(s => s.ItemAppId == item.Id).ToDictionaryAsync(s => s.Id, s => s.Status);
                foreach (var serial in entries.Where(t => t.SerialId is not null).GroupBy(t => t.SerialId!.Value))
                {
                    Assert.Equal(status[serial.Key] == SerialStatus.InStock ? 1m : 0m, serial.Sum(t => t.Quantity));
                }
            }

            Assert.True(await db.BatchLevel.AllAsync(l => l.Quantity >= 0m));
            return 0;
        });
    }
}

/// <summary>The test classes that share one <see cref="TrackingFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class TrackingCollection : ICollectionFixture<TrackingFactory>
{
    public const string Name = "tracking";
}
