using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Tracking;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tracking.Business;

/// <summary>What the services of the module share in one call: who acts, today in the company, the settings, the contracts of other modules and how an item is tracked.</summary>
internal sealed class TrackingScope(IServiceProvider services, TrackingDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<TrackingModule> settings)
{
    /// <summary>How often it asks for an item another one holds before it waits in line.</summary>
    private const int Attempts = 200;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    public TrackingDbContext Db => db;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    public IItemReader Items => services.GetRequiredService<IItemReader>();

    public IStockReader Stock => services.GetRequiredService<IStockReader>();

    public IStockJournal Journal => services.GetRequiredService<IStockJournal>();

    public IContactReader Contacts => services.GetRequiredService<IContactReader>();

    public IDocuments Documents => services.GetRequiredService<IDocuments>();

    public IDocumentTypes Types => services.GetRequiredService<IDocumentTypes>();

    /// <summary>The records of other modules that are no documents, and whom they are for.</summary>
    public IRecordLinks Records => services.GetRequiredService<IRecordLinks>();

    /// <summary>How many days before a best before date people are told, for an item without a number of its own.</summary>
    public int WarnDays => settings.GetInt(TrackingModule.WarnDaysKey, TrackingModule.WarnDaysDefault);

    /// <summary>Whether a batch whose date is over may not leave.</summary>
    public bool BlockExpired => settings.GetBool(TrackingModule.BlockExpiredKey);

    /// <summary>Whether what expires first is proposed first.</summary>
    public bool SuggestEarliest => settings.GetBool(TrackingModule.SuggestEarliestKey);

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    /// <summary>The language of what the module writes for everybody (a notification).</summary>
    public async Task<string> CompanyLanguageAsync(CancellationToken ct) =>
        BizLanguages.Normalize((await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct))?.Language);

    /// <summary>Stops a call without a company or without one of <paramref name="rights"/>.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public void Demand(params string[] rights)
    {
        if (Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        foreach (var right in rights)
        {
            Actor.Demand(right);
        }
    }

    /// <summary>How an item is tracked; null for one nobody set.</summary>
    public Task<ItemTracking?> SetupAsync(Guid item, CancellationToken ct) => db.ItemTracking.AsNoTracking().FirstOrDefaultAsync(t => t.ItemAppId == item, ct);

    /// <summary>How an item is tracked while the stock counts it; null for one without numbers, and for one nobody counts any more: it asks for none, whatever is set.</summary>
    public async Task<ItemTracking?> TrackedAsync(Guid item, CancellationToken ct) =>
        await SetupAsync(item, ct) is { Mode: not TrackingMode.None } setup && await Items.FindAsync(item, ct) is not { TracksStock: false } ? setup : null;

    /// <summary>
    /// A transaction that holds the item. Whoever has to wait gives its connection back meanwhile: the one that holds the item reads the stock and the documents on
    /// others, and many bookings of one item at once would leave it none.
    /// </summary>
    public async Task<IDbContextTransaction> HoldAsync(Guid item, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var transaction = await db.Database.BeginTransactionAsync(ct);
            try
            {
                if (attempt == Attempts)
                {
                    await db.HoldItemAsync(item, ct);
                    return transaction;
                }

                if (await db.TryHoldItemAsync(item, ct))
                {
                    return transaction;
                }
            }
            catch
            {
                await transaction.DisposeAsync();
                throw;
            }

            await transaction.DisposeAsync();
            await Task.Delay(Pause, ct);
        }
    }

    /// <summary>
    /// Follows the journal of an item before a number is refused or accepted for good: the event of the booking just before may still be on its way. On a connection
    /// of its own, for the caller may be inside a booking that is taken back.
    /// </summary>
    public async Task FreshAsync(Guid item, CancellationToken ct)
    {
        if (Actor.CompanyId is not { } company || !Journal.Available
            || await db.TrackingPosition.AsNoTracking().Where(p => p.ItemAppId == item).Select(p => (long?)p.Sequence).FirstOrDefaultAsync(ct) is not { } read
            || (await Journal.AfterAsync(item, read, 1, ct)).Count == 0)
        {
            return;
        }

        await using var other = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        using (other.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
        {
            await other.ServiceProvider.GetRequiredService<JournalFollower>().CatchUpAsync(item, ct);
        }
    }

    /// <summary>The items of the ids by their id; one that is gone is missing.</summary>
    public async Task<IReadOnlyDictionary<Guid, ItemRef>> ItemsAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        ids.Distinct().ToList() is { Count: > 0 } wanted ? (await Items.FindManyAsync(wanted, ct)).ToDictionary(i => i.AppId) : new Dictionary<Guid, ItemRef>();

    /// <summary>The locations by their id.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> PlacesAsync(CancellationToken ct) => (await Stock.LocationsAsync(ct)).ToDictionary(l => l.Id, l => l.Name);

    /// <summary>
    /// Whether the actor may see documents of <paramref name="type"/>, or records of that kind of another module, on or off (an order of the production): neither their
    /// numbers nor their contacts are answered else. What belongs to the stock itself is shown.
    /// </summary>
    public bool Sees(string? type) => type is null
        || (Types.Find(type) is { } known
            ? Actor.Has(known.Definition.ReadPermission)
            : services.GetRequiredService<IModules>().AllContributions<RecordTypeDefinition>().FirstOrDefault(t => t.Type == type && t.ModuleId != ModuleIds.Stock) is not { Right: { } right }
              || Actor.Has(right));

    /// <summary>
    /// Whether the actor may have the contacts of <paramref name="type"/> on a list for a recall. Nobody has the rights of a module that is off, but the goods are out there all the same:
    /// then the right to read contacts is enough.
    /// </summary>
    public bool SeesForRecall(string type)
    {
        var modules = services.GetRequiredService<IModules>();
        var owner = Types.Find(type)?.Definition.ModuleId ?? modules.AllContributions<RecordTypeDefinition>().FirstOrDefault(t => t.Type == type)?.ModuleId;
        return owner is null || modules.IsOn(owner, Actor.CompanyId) ? Sees(type) : Actor.Has("contacts.read");
    }

    /// <summary>A day in <paramref name="language"/>.</summary>
    public static string Day(DateOnly day, string? language) => day.ToString("d", CultureOf(language));

    /// <summary>A quantity in <paramref name="language"/>, without zeros at its end.</summary>
    public static string Number(decimal quantity, string? language) => quantity.ToString("#,##0.###", CultureOf(language));

    /// <summary>The most characters of a number, as an error names them.</summary>
    public static string LengthOf(TrackingMode mode) => (mode == TrackingMode.Serial ? TrackingRules.SerialLength : TrackingRules.BatchLength).ToString(CultureInfo.InvariantCulture);

    private static CultureInfo CultureOf(string? language) => CultureInfo.GetCultureInfo(BizLanguages.Normalize(language) == "de" ? "de-DE" : "en-GB");
}

/// <summary>The errors of the module: a code, a text of the catalogue and the field of the input it belongs to.</summary>
internal static class TrackingError
{
    public static BizException Of(string code, string key, string? field = null, params object[] args) => new(code, key, args) { Field = field };

    public static BizException NotFound() => new("not_found", "tracking.Error.NotFound");

    /// <summary>The trimmed text; null for an empty one, refused when it is longer than <paramref name="max"/>.</summary>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is null || clean.Length <= max ? clean : throw Of("too_long", "tracking.Error.TooLong", field, max);
    }
}
