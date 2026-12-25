using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Production.Data;
using MatBiz.Production.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Production.Business;

/// <summary>What the services of the module share in one call: who acts, the module's database, items, stock and numbers of the others, each asked anew.</summary>
internal sealed class ProductionScope(IServiceProvider services)
{
    public IBizHost Host { get; } = services.GetRequiredService<IBizHost>();

    public ProductionDbContext Db => field ??= services.GetRequiredService<ProductionDbContext>();

    public ISettingValues Settings => field ??= services.GetRequiredService<IModuleSettings<ProductionModule>>();

    public ILineExtensions Extensions => field ??= services.GetRequiredService<ILineExtensions>();

    public INumbers Numbers => field ??= services.GetRequiredService<INumbers>();

    public IItemReader Items => services.GetRequiredService<IItemReader>();

    public IStockReader Stock => services.GetRequiredService<IStockReader>();

    public IStockBooking Booking => services.GetRequiredService<IStockBooking>();

    public ITrackingReader Tracking => services.GetRequiredService<ITrackingReader>();

    public BizActor Actor => Host.Actor;

    public DateTime Now => Host.Clock.GetUtcNow().UtcDateTime;

    /// <summary>Whether what is reported as done is booked, and what open orders need is held.</summary>
    public bool BooksStock => Settings.GetBool(ProductionModule.BookStock);

    /// <summary>The actor's company.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public long Company => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Demands a right of the module and a company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public void Demand(string right)
    {
        Actor.Demand(right);
        _ = Company;
    }

    public Task<DateOnly> TodayAsync(CancellationToken ct) => services.GetRequiredService<ICompanyClock>().TodayAsync(ct);

    public static BizException Error(string code, string key, string? field = null, params object[] args) => new(code, key, args) { Field = field };

    /// <summary>The trimmed text, null for an empty one, refused when it is longer than <paramref name="max"/>.</summary>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is null || clean.Length <= max ? clean : throw Error("too_long", "production.Error.TooLong", field, max);
    }

    public static string Cut(string text, int max) => text.Length <= max ? text : text[..max];

    /// <summary>The name of an article nobody finds any more.</summary>
    public string Gone => Text.In(Actor.Language, "production.Item.Gone");

    public async Task<Dictionary<Guid, ItemRef>> ItemsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        return wanted.Count == 0 ? [] : (await Items.FindManyAsync(wanted, ct)).ToDictionary(i => i.AppId);
    }

    /// <summary>What is there of the articles the stock keeps count of.</summary>
    public async Task<Dictionary<Guid, StockLevelDto>> LevelsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        return wanted.Count == 0 ? [] : (await Stock.LevelsAsync(wanted, ct)).ToDictionary(l => l.ItemId);
    }

    /// <summary>What a unit of an article costs now: the average of the stock, or its purchase price. Null when nobody knows, or the actor may not see it.</summary>
    public static decimal? CostOf(Guid item, IReadOnlyDictionary<Guid, StockLevelDto> levels, IReadOnlyDictionary<Guid, ItemRef> items) =>
        levels.TryGetValue(item, out var level) ? level.AverageCost : items.GetValueOrDefault(item)?.PurchasePrice;

    /// <summary>The location everything is booked at; null while the stock has none (the first booking makes it).</summary>
    public async Task<Guid?> HomeAsync(CancellationToken ct) => (await Stock.LocationsAsync(ct)) is [var first, ..] ? first.Id : null;

    public static IReadOnlyDictionary<string, JsonElement> Read(string extensions) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(extensions, BizJson.Options) ?? [];

    public static string Write(IReadOnlyDictionary<string, JsonElement> extensions) => extensions.Count == 0 ? "{}" : JsonSerializer.Serialize(extensions, BizJson.Options);

    /// <summary>The scope of the lines of an order for the extensions of other modules: it moves goods, so numbers are asked for.</summary>
    public static LineScope Lines { get; } = new(ProductionNames.OrderRecord, MovesGoods: true);

    /// <summary>A line as an extension sees it: what leaves the stock is more than 0, what comes in less, as at a delivery note.</summary>
    public static LineContext Line(Guid order, Guid line, Guid item, decimal quantity, Guid? location) => new(ProductionNames.OrderRecord, order, line, item, quantity) { LocationId = location };

    /// <summary>The bills of the company as the components of each article, without the one of <paramref name="without"/>.</summary>
    public async Task<Dictionary<Guid, IReadOnlyList<Guid>>> TreeAsync(Guid? without, CancellationToken ct) =>
        (await Db.BomLine.AsNoTracking().Where(l => without == null || l.Bom!.ItemId != without).Select(l => new { l.Bom!.ItemId, l.ComponentId }).ToListAsync(ct))
            .GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => (IReadOnlyList<Guid>)[.. g.Select(l => l.ComponentId)]);

    /// <summary>Which of these articles have a bill of materials.</summary>
    public async Task<HashSet<Guid>> WithBomAsync(IReadOnlyList<Guid> items, CancellationToken ct) =>
        items.Count == 0 ? [] : [.. await Db.Bom.AsNoTracking().Where(b => items.Contains(b.ItemId)).Select(b => b.ItemId).ToListAsync(ct)];

    /// <summary>
    /// With <see cref="ProductionModule.RequireComponents"/> only one worker at a time reports or books in the company, until the transaction ends: whoever looks whether the
    /// components are there finds everything booked and written down, or still waiting, never something between. Taken before the order is held.
    /// </summary>
    public Task OneReportAsync(CancellationToken ct) => Settings.GetBool(ProductionModule.RequireComponents) ? Db.LockAllAsync<ProductionOutput>(ct) : Task.CompletedTask;

    /// <summary>The order with everything that belongs to it, held until the transaction ends.</summary>
    public async Task<ProductionOrder?> HoldAsync(Guid order, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        if (await Db.ProductionOrder.FirstOrDefaultAsync(o => o.AppId == order, ct) is not { } held || !await Db.LockAsync(held, ct))
        {
            return null;
        }

        // only now: what was read before the row was held may be old
        await Db.OrderComponent.Where(c => c.OrderId == held.Id).OrderBy(c => c.Position).LoadAsync(ct);
        await Db.ProductionOutput.Where(o => o.OrderId == held.Id).OrderBy(o => o.Id).LoadAsync(ct);
        await Db.OutputComponent.Where(c => c.Output!.OrderId == held.Id).LoadAsync(ct);
        return held;
    }
}
