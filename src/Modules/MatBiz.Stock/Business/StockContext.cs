using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Stock.Data;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Stock.Business;

/// <summary>
/// What the services of the module share in one call: the actor, the module's database, the kernel's services and the items, each taken when first
/// needed, and the questions every one of them asks (the company, who sees costs, which location is meant, which items the stock counts).
/// </summary>
internal sealed class StockContext(IServiceProvider services)
{
    public IBizHost Host { get; } = services.GetRequiredService<IBizHost>();

    public StockDbContext Db => field ??= services.GetRequiredService<StockDbContext>();

    public StockSql Sql => field ??= new StockSql(Db, Host);

    public ISettingValues Settings => field ??= services.GetRequiredService<IModuleSettings<StockModule>>();

    public IModules Modules => field ??= services.GetRequiredService<IModules>();

    public ILineExtensions Extensions => field ??= services.GetRequiredService<ILineExtensions>();

    /// <summary>The items, asked anew each time: the kernel answers with the module's or the empty reader.</summary>
    public IItemReader Items => services.GetRequiredService<IItemReader>();

    /// <summary>What is ordered (W-03), asked anew each time as well.</summary>
    public IPurchaseReader Purchasing => services.GetRequiredService<IPurchaseReader>();

    /// <summary>The months that are closed (S-03), asked anew each time as well.</summary>
    public IPeriodLocks Periods => services.GetRequiredService<IPeriodLocks>();

    public BizActor Actor => Host.Actor;

    /// <summary>The actor's company.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public long Company => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Whether the actor sees what goods cost: the company keeps purchase prices and the actor has the right of the module items.</summary>
    public bool SeesCosts => Items.SeesPurchasePrices;

    /// <summary>
    /// The kinds of document, and of record of another module (E-08), the actor may not read: neither their numbers nor their ids are answered, found or sorted
    /// by. What belongs to the stock itself (a location, a stocktake) is never among them. A module that is off counts too: its movements stay in the journal.
    /// </summary>
    public IReadOnlyList<string> HiddenDocuments() =>
    [
        .. services.GetRequiredService<IDocumentTypes>().All.Where(t => !Actor.Has(t.Definition.ReadPermission)).Select(t => t.Definition.Id)
            .Union(Modules.AllContributions<RecordTypeDefinition>().Where(t => t is { Right: { } right } && t.ModuleId != ModuleIds.Stock && !Actor.Has(right)).Select(t => t.Type)),
    ];

    public DateTime Now => Host.Clock.GetUtcNow().UtcDateTime;

    /// <summary>Demands a right of the module and a company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public void Demand(string right)
    {
        Actor.Demand(right);
        _ = Company;
    }

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct) => services.GetRequiredService<ICompanyClock>().TodayAsync(ct);

    /// <summary>The day of a moment (UTC) in the company.</summary>
    public async Task<Func<DateTime, DateOnly>> DaysAsync(CancellationToken ct)
    {
        var zone = (await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct)).TimeZone;
        return moment => DateOnly.FromDateTime(HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(moment, DateTimeKind.Utc)), zone));
    }

    /// <summary>The currency of the company.</summary>
    public async Task<string> CurrencyAsync(CancellationToken ct) =>
        (await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct)).Currency;

    /// <summary>An item the stock keeps count of.</summary>
    /// <exception cref="BizException"><c>unknown_item</c> (none, one of another company), <c>not_tracked</c> (a service, goods nobody counts).</exception>
    public async Task<ItemRef> ItemAsync(Guid? id, string field, CancellationToken ct)
    {
        var item = id is { } given && given != Guid.Empty ? await Items.FindAsync(given, ct) : throw StockError.Of("required", "stock.Error.ItemRequired", field);
        if (item is null)
        {
            throw StockError.Of("unknown_item", "stock.Error.ItemUnknown", field);
        }

        return item.TracksStock ? item : throw StockError.Of("not_tracked", "stock.Error.NotTracked", field, item.Name);
    }

    /// <summary>The location <paramref name="id"/> of the company that can be booked at; the default one for null (made when there is none yet).</summary>
    /// <exception cref="BizException"><c>unknown_location</c> (none, one of another company), <c>location_inactive</c>.</exception>
    public async Task<Location> LocationAsync(Guid? id, string field, CancellationToken ct)
    {
        if (id is not { } given || given == Guid.Empty)
        {
            return await DefaultLocationAsync(ct);
        }

        var location = await Db.Location.AsNoTracking().FirstOrDefaultAsync(l => l.AppId == given, ct)
                       ?? throw StockError.Of("unknown_location", "stock.Error.LocationUnknown", field);
        return location.IsActive ? location : throw StockError.Of("location_inactive", "stock.Error.LocationInactive", field, location.Name);
    }

    /// <summary>The default location; the first booking of a company makes it. Needs a transaction then.</summary>
    public async Task<Location> DefaultLocationAsync(CancellationToken ct)
    {
        if (await Db.Location.AsNoTracking().FirstOrDefaultAsync(l => l.IsDefault, ct) is { } known)
        {
            return known;
        }

        // two first bookings at once: the second waits here and finds what the first made
        await Db.LockAllAsync<Location>(ct);
        if (await Db.Location.AsNoTracking().FirstOrDefaultAsync(l => l.IsDefault, ct) is { } made)
        {
            return made;
        }

        var first = new Location { Code = LocationService.FirstCode, Name = Kernel.Texts.Text.In(Actor.Language, "stock.Location.First"), IsDefault = true, IsActive = true };
        Db.Location.Add(first);
        await Db.SaveChangesAsync(ct);
        return first;
    }
}

/// <summary>The errors of the module: a code, a text of the catalogue and the field of the input it belongs to.</summary>
internal static class StockError
{
    public static BizException Of(string code, string key, string? field, params object[] args) => new(code, key, args) { Field = field };

    /// <summary>The trimmed text; null for an empty one.</summary>
    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>The trimmed text, refused when it is longer than <paramref name="max"/>.</summary>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = Clean(text);
        return clean is null || clean.Length <= max ? clean : throw Of("too_long", "stock.Error.TooLong", field, max);
    }
}
