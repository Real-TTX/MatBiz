using System.Collections.Concurrent;
using System.Text.Json;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain;
using MatBiz.Domain.Pos;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Pos.Business;
using MatBiz.Stock.Business;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Pos;

/// <summary>The app of the tests of the till (E-10): the module with the real documents, items, stock and serial numbers. The device that signs is a sham and off unless a test asks for it.</summary>
public sealed class PosFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string PosApi = "/api/apps/v1/pos/";

    public PosFactory()
        : base(services =>
        {
            services.AddSingleton<SignerProbe>();
            services.AddSingleton<BookingStop>();
            var booking = services.Last(d => d.ServiceType == typeof(IStockBooking));
            services.AddScoped<IStockBooking>(sp => new StoppableBooking(
                (IStockBooking)(booking.ImplementationFactory?.Invoke(sp) ?? ActivatorUtilities.CreateInstance(sp, booking.ImplementationType!)), sp.GetRequiredService<BookingStop>(), sp.GetRequiredService<IBizHost>()));
            services.AddScoped<IReceiptSigner>(sp => new ShamSigner(sp.GetRequiredService<SignerProbe>(), sp.GetRequiredService<IBizHost>()));
        })
    {
    }

    /// <summary>Who signs, and what was signed.</summary>
    public SignerProbe Signer => Services.GetRequiredService<SignerProbe>();

    /// <summary>The companies whose stock takes nothing: as after a stop between a sale and its booking.</summary>
    public ConcurrentDictionary<long, bool> Stopped => Services.GetRequiredService<BookingStop>().On;

    /// <summary>A company with the till on, and its first till.</summary>
    public async Task<(BizActor Admin, PosRegisterDto Till)> TillAsync(string country = "DE", bool stock = false)
    {
        var admin = TestActors.Admin(await CompanyAsync("Kasse", country));
        await SwitchAsync(admin, ModuleIds.Pos, true);
        if (stock)
        {
            await SwitchAsync(admin, ModuleIds.Stock, true);
        }

        return (admin, Assert.Single(await RegistersAsync(admin, r => r.ListAsync())));
    }

    /// <summary>The same with an open shift that has 100.00 in the drawer.</summary>
    public async Task<(BizActor Admin, PosRegisterDto Till, PosShiftDto Shift)> OpenAsync(string country = "DE", bool stock = false)
    {
        var (admin, till) = await TillAsync(country, stock);
        return (admin, till, await ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(100m))));
    }

    public Task SwitchAsync(BizActor admin, string module, bool on) => AsAsync(admin, sp => on
        ? sp.GetRequiredService<ModuleSwitchService>().EnableAsync(module, withRequirements: true)
        : (Task)sp.GetRequiredService<ModuleSwitchService>().DisableAsync(module));

    public Task<T> RegistersAsync<T>(BizActor actor, Func<RegisterService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<RegisterService>()));

    public Task<T> ShiftsAsync<T>(BizActor actor, Func<ShiftService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ShiftService>()));

    public Task<T> SalesAsync<T>(BizActor actor, Func<SaleService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<SaleService>()));

    /// <summary>An item for <paramref name="gross"/>, tax included.</summary>
    public Task<ItemDto> ItemAsync(BizActor actor, string name, decimal? gross, bool counted = false, string rate = "standard", string? number = null) => AsAsync(actor, sp =>
        sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Number = number, Name = name, SalesPrice = gross, PriceMode = PriceMode.Gross, TracksStock = counted, RateClass = rate }));

    /// <summary>A basket of one each, paid in cash with the exact amount unless said otherwise.</summary>
    public static PosSaleInput Basket(PosRegisterDto till, IEnumerable<PosSaleLineInput> lines, params PosTenderInput[] payments) =>
        new() { RegisterId = till.Id, Lines = [.. lines], Payments = payments };

    public static PosSaleLineInput Line(ItemDto item, decimal quantity = 1m) => new() { ItemId = item.Id, Quantity = quantity };

    public static PosTenderInput Cash(decimal amount) => new(TenderKind.Cash, amount);

    /// <summary>Sells one line for its exact price in cash.</summary>
    public Task<PosSaleDto> SellAsync(BizActor actor, PosRegisterDto till, ItemDto item, decimal cash, decimal quantity = 1m, string? key = null) =>
        SalesAsync(actor, s => s.CompleteAsync(Basket(till, [Line(item, quantity)], Cash(cash)), key ?? NewKey()));

    public static string NewKey() => Guid.CreateVersion7().ToString("D");

    public Task CompanyAsAsync(BizActor admin, Func<CompanyInput, CompanyInput> change) => AsAsync(admin, async sp =>
    {
        var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
        await sp.GetRequiredService<CompanyService>().SaveAsync(master.Id, change(master.ToInput()), master.Revision);
    });

    /// <summary>Stores settings of the till.</summary>
    public async Task PosSettingAsync(BizActor admin, string key, string? value) => Assert.Empty((await AsAsync(admin, sp => sp.GetRequiredService<SettingsService>().SaveAsync(
        ModuleIds.Pos, Contracts.Settings.SettingScope.Company, new Contracts.Settings.SettingsInput(new Dictionary<string, string?> { [key] = value })))).Errors);

    /// <summary>What is in stock of an item.</summary>
    public async Task<decimal> OnHandAsync(BizActor actor, ItemDto item) => (await AsAsync(actor, sp => sp.GetRequiredService<StockService>().LevelAsync(item.Id)))?.OnHand ?? 0m;

    public Task PutInAsync(BizActor actor, ItemDto item, decimal quantity, params string[] serials) => AsAsync(actor, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput
    {
        ItemId = item.Id, Quantity = quantity, Extensions = serials.Length == 0 ? null : Serials(serials),
    }));

    /// <summary>Serial numbers at a line, as the page keeps them.</summary>
    public static IReadOnlyDictionary<string, JsonElement> Serials(params string[] numbers) =>
        new Dictionary<string, JsonElement> { [TrackingNames.Numbers] = JsonSerializer.SerializeToElement(new { serials = string.Join('\n', numbers) }) };

    /// <summary>Goods with serial numbers, the numbers in stock.</summary>
    public async Task<ItemDto> SerialItemAsync(BizActor admin, decimal gross, params string[] numbers)
    {
        await SwitchAsync(admin, ModuleIds.Tracking, true);
        var item = await ItemAsync(admin, "Verstaerker", gross, counted: true);
        await AsAsync(admin, sp => sp.GetRequiredService<TrackingSetupService>().SetAsync(item.Id, new TrackingSetupInput(TrackingMode.Serial, false)));
        await PutInAsync(admin, item, numbers.Length, numbers);
        return item;
    }

    /// <summary>Delivers every event that waits.</summary>
    public async Task DispatchAsync()
    {
        while (await Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync() > 0)
        {
        }
    }

    /// <summary>How many rows of the company a table has.</summary>
    public Task<long> CountAsync(BizActor actor, string table, string where = "TRUE") => AsAsync(actor, async sp =>
        await sp.GetRequiredService<KernelDbContext>().Database.SqlQueryRaw<long>(Of(actor, $"SELECT count(*) AS \"Value\" FROM {table}", where)).SingleAsync());

    /// <summary>Changes the tables of the company by hand: what a stop in between leaves behind.</summary>
    public Task ExecuteAsync(BizActor actor, string table, string set, string where) => AsAsync(actor, sp =>
        sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlRawAsync(Of(actor, $"UPDATE {table} SET {set}", where)));

    private static string Of(BizActor actor, string statement, string where) => $"{statement} WHERE \"CompanyId\" = {actor.CompanyId} AND {where}";
}

/// <summary>The companies with a device that signs, and what it was given.</summary>
public sealed class SignerProbe
{
    public ConcurrentDictionary<long, bool> On { get; } = new();

    public ConcurrentQueue<ReceiptToSign> Signed { get; } = new();
}

/// <summary>A device that signs everything with the same line.</summary>
public sealed class ShamSigner(SignerProbe probe, IBizHost host) : IReceiptSigner
{
    public bool Available => host.Actor.CompanyId is { } company && probe.On.ContainsKey(company);

    public Task<ReceiptSignature?> SignAsync(ReceiptToSign receipt, CancellationToken ct = default)
    {
        probe.Signed.Enqueue(receipt);
        return Task.FromResult<ReceiptSignature?>(new ReceiptSignature("sham", JsonSerializer.SerializeToElement(new { counter = 1 }), ["Signaturprobe"]));
    }
}

/// <summary>The companies whose stock takes nothing.</summary>
public sealed class BookingStop
{
    public ConcurrentDictionary<long, bool> On { get; } = new();
}

/// <summary>The real booking, unless a test stopped it.</summary>
public sealed class StoppableBooking(IStockBooking inner, BookingStop stop, IBizHost host) : IStockBooking
{
    public bool Available => inner.Available;

    public Task<StockBookingResult> BookAsync(StockSource source, string key, IReadOnlyList<StockBookingLine> lines, CancellationToken ct = default) =>
        stop.On.ContainsKey(host.Actor.CompanyId ?? 0) ? throw new InvalidOperationException("The test stopped the stock.") : inner.BookAsync(source, key, lines, ct);

    public Task<StockBookingResult> ReverseAsync(StockSource source, string key, CancellationToken ct = default) => inner.ReverseAsync(source, key, ct);

    public Task ReserveAsync(StockSource source, IReadOnlyList<StockHoldLine> lines, CancellationToken ct = default) => inner.ReserveAsync(source, lines, ct);
}

/// <summary>The test classes that share one <see cref="PosFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class PosCollection : ICollectionFixture<PosFactory>
{
    public const string Name = "pos";
}
