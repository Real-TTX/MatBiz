using MatBiz.Contracts.Items;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>What is at one location: booked and reserved, and when either changed last.</summary>
internal sealed record StockPlace(long LocationId, decimal OnHand, decimal Reserved, DateTime Moved);

/// <summary>An item with everything the stock knows of it. The cost is null for whoever may not see it.</summary>
internal sealed record StockItem(TrackedItem Item, decimal? ReorderLevel, decimal? TargetLevel, long Revision, decimal? Cost, IReadOnlyList<StockPlace> Places)
{
    public decimal OnHand { get; } = Places.Sum(p => p.OnHand);

    public decimal Reserved { get; } = Places.Sum(p => p.Reserved);

    public bool IsLow => StockRules.IsBelowReorderLevel(OnHand, ReorderLevel);
}

/// <summary>A location as the reading needs it.</summary>
internal sealed record StockSite(long Id, Guid AppId, string Code, string Name, bool IsDefault, bool IsActive);

/// <summary>
/// Reads stocks with a few queries for all of them, never one for each item: the items from the module items, levels, reservations and settings
/// from here. It asks for no right; whoever answers a person does. A cost is there only for someone who may see purchase prices.
/// </summary>
internal sealed class StockLevels(StockContext context)
{
    private IReadOnlyList<StockSite>? _sites;

    /// <summary>Every location, the default one first.</summary>
    public async Task<IReadOnlyList<StockSite>> SitesAsync(CancellationToken ct) =>
        _sites ??= await context.Db.Location.AsNoTracking()
            .OrderByDescending(l => l.IsDefault).ThenByDescending(l => l.IsActive).ThenBy(l => l.Name).ThenBy(l => l.Id)
            .Select(l => new StockSite(l.Id, l.AppId, l.Code, l.Name, l.IsDefault, l.IsActive))
            .ToListAsync(ct);

    /// <summary>Every item the stock counts (those that match <paramref name="search"/>), by number.</summary>
    public async Task<IReadOnlyList<StockItem>> AllAsync(string? search, CancellationToken ct) =>
        await FillAsync(await context.Items.TrackedAsync(search, ct), all: true, ct);

    /// <summary>The items <paramref name="ids"/> the stock counts, by number.</summary>
    public async Task<IReadOnlyList<StockItem>> ForAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var items = ids.Count == 0 ? [] : await context.Items.FindManyAsync(ids, ct);
        return await FillAsync([.. items.Where(i => i.TracksStock).Select(i => new TrackedItem(i.AppId, i.Number, i.Name, i.Category, i.UnitLabel, i.PurchasePrice))], all: false, ct);
    }

    /// <summary>The stock of an item as the contract says it.</summary>
    public async Task<IReadOnlyList<StockLevelDto>> DtosAsync(IEnumerable<StockItem> items, CancellationToken ct)
    {
        var sites = await SitesAsync(ct);
        return [.. items.Select(i => new StockLevelDto
        {
            ItemId = i.Item.AppId,
            ItemNumber = i.Item.Number,
            ItemName = i.Item.Name,
            Unit = i.Item.UnitLabel,
            OnHand = i.OnHand,
            Reserved = i.Reserved,
            Available = StockRules.Available(i.OnHand, i.Reserved),
            ReorderLevel = i.ReorderLevel,
            TargetLevel = i.TargetLevel,
            IsLow = i.IsLow,
            AverageCost = i.Cost,
            Value = i.Cost is null ? null : StockRules.Value(i.OnHand, i.Cost),
            Locations = [.. sites.SelectMany(s => i.Places.Where(p => p.LocationId == s.Id && (p.OnHand != 0m || p.Reserved != 0m)).Select(p => new StockAtLocationDto
            {
                LocationId = s.AppId,
                Code = s.Code,
                Name = s.Name,
                OnHand = p.OnHand,
                Reserved = p.Reserved,
                Available = StockRules.Available(p.OnHand, p.Reserved),
            }))],
            Revision = i.Revision,
        })];
    }

    private async Task<IReadOnlyList<StockItem>> FillAsync(IReadOnlyList<TrackedItem> items, bool all, CancellationToken ct)
    {
        if (items.Count == 0)
        {
            return [];
        }

        var db = context.Db;
        var ids = items.Select(i => i.AppId).ToList();
        var levels = db.StockLevel.AsNoTracking();
        var held = db.StockReservation.AsNoTracking();
        var known = db.StockSetting.AsNoTracking();
        if (!all)
        {
            (levels, held, known) = (levels.Where(l => ids.Contains(l.ItemId)), held.Where(r => ids.Contains(r.ItemId)), known.Where(s => ids.Contains(s.ItemId)));
        }

        var there = (await levels.Select(l => new { l.ItemId, l.LocationId, l.Quantity, l.UpdateDate }).ToListAsync(ct)).ToLookup(l => l.ItemId);
        var reserved = (await held.GroupBy(r => new { r.ItemId, r.LocationId }).Select(g => new { g.Key.ItemId, g.Key.LocationId, Quantity = g.Sum(r => r.Quantity) }).ToListAsync(ct))
            .ToDictionary(r => (r.ItemId, r.LocationId), r => r.Quantity);
        var settings = await known.Select(s => new { s.ItemId, s.ReorderLevel, s.TargetLevel, s.AverageCost, s.ReorderRevision }).ToDictionaryAsync(s => s.ItemId, ct);
        var sees = context.SeesCosts;
        return [.. items.Select(item =>
        {
            // a reservation always has a level row beside it (OrderStock), so the levels name every place
            var setting = settings.GetValueOrDefault(item.AppId);
            return new StockItem(
                item,
                setting?.ReorderLevel,
                setting?.TargetLevel,
                setting?.ReorderRevision ?? 0,
                sees ? setting?.AverageCost ?? item.PurchasePrice : null,
                [.. there[item.AppId].Select(l => new StockPlace(l.LocationId, l.Quantity, reserved.GetValueOrDefault((l.ItemId, l.LocationId)), l.UpdateDate))]);
        })];
    }
}
