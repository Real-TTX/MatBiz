using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Domain;
using MatBiz.Domain.Items;
using MatBiz.Items.Models;
using MatBiz.Kernel.Lists;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Items.Business;

/// <summary>
/// <see cref="IItemReader"/> while the module is on (the kernel resolves it per call, <c>Provides</c> in the manifest): items of the actor's
/// company for other modules. It asks for no right of the module; the purchase price only with <see cref="ItemsModule.PurchasePrices"/>.
/// </summary>
internal sealed class ItemReader : IItemReader
{
    private readonly ItemContext _context;

    public ItemReader(ItemContext context)
    {
        _context = context;
    }

    public bool Available => true;

    public async Task<ItemRef?> FindAsync(Guid appId, CancellationToken ct = default) =>
        (await FindManyAsync([appId], ct)).FirstOrDefault();

    public async Task<IReadOnlyList<ItemRef>> FindManyAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(appIds);
        if (_context.Actor.CompanyId is null || appIds.Count == 0)
        {
            return [];
        }

        var ids = appIds.Distinct().ToList();
        return await RefsAsync(_context.Db.Item.Where(i => ids.Contains(i.AppId)), ct);
    }

    public async Task<IReadOnlyList<ItemRef>> SearchAsync(string text, int max = 20, ItemKind? kind = null, CancellationToken ct = default)
    {
        var term = text?.Trim() ?? string.Empty;
        if (_context.Actor.CompanyId is null || term.Length == 0)
        {
            return [];
        }

        var pattern = SqlLike.Contains(term);
        var query = _context.Db.Item.Where(i => i.Status == ItemStatus.Active
                                                && (i.Number == term || i.Gtin == term || EF.Functions.ILike(i.Name, pattern, SqlLike.Escape)));
        if (kind is { } only)
        {
            query = query.Where(i => i.Kind == only);
        }

        // exact numbers and GTINs first, then by number
        query = query.OrderBy(i => i.Number == term || i.Gtin == term ? 0 : 1).ThenBy(i => i.Number).Take(Math.Clamp(max, 1, 100));
        return await RefsAsync(query, ct, keepOrder: true);
    }

    public async Task<ItemRef?> FindByNumberAsync(string number, CancellationToken ct = default)
    {
        var exact = number?.Trim() ?? string.Empty;
        return _context.Actor.CompanyId is null || exact.Length == 0 ? null : (await RefsAsync(_context.Db.Item.Where(i => i.Number == exact), ct)).FirstOrDefault();
    }

    public async Task<ItemLine?> LineAsync(ItemLineRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_context.Actor.CompanyId is null)
        {
            return null;
        }

        var item = await _context.Db.Item.AsNoTracking().Include(i => i.Prices).FirstOrDefaultAsync(i => i.AppId == request.ItemAppId, ct);
        if (item is null)
        {
            return null;
        }

        // without the module contacts there are no price groups: their prices do not count
        var groups = _context.HasPriceGroups;
        var tiers = item.Prices.Where(p => groups || p.PriceGroup is null)
            .Select(p => new PriceTier(p.MinQuantity, p.Price, p.PriceGroup, p.ValidFrom, p.ValidTo));
        var (price, tier) = PriceRules.Choose(item.SalesPrice, tiers, request.Quantity, groups ? request.PriceGroup : null, request.Day);
        if (price is { } amount && item.PriceMode != request.PriceMode)
        {
            var rates = await _context.RatesAsync(request.Day, ct);
            if (!rates.TryGetValue(item.RateClass, out var percent))
            {
                throw new BizException("tax_rate_missing", "items.Error.RateMissing", item.RateClass, request.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            }

            price = ItemMath.Convert(amount, item.PriceMode, request.PriceMode, percent);
        }

        return new ItemLine(item.Number, item.Name, item.ShortDescription, item.Unit, price, item.RateClass, item.TracksStock, tier is not null)
        {
            UnitLabel = await _context.UnitLabelAsync(item.Unit, ct),
        };
    }

    public async Task<IReadOnlyList<ItemImageDto>> ImagesAsync(Guid appId, CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null)
        {
            return [];
        }

        var images = await new ItemImageService(_context).ReadAsync(appId, ct);
        return [.. images.OrderByDescending(i => i.IsMain).ThenBy(i => i.SortOrder)];
    }

    public async Task<IReadOnlyList<ItemRef>> VariantsAsync(Guid appId, CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null)
        {
            return [];
        }

        return await RefsAsync(_context.Db.Item.Where(i => i.Parent != null && i.Parent.AppId == appId).OrderBy(i => i.Number), ct, keepOrder: true);
    }

    public bool SeesPurchasePrices => _context.SeesPurchasePrices;

    public async Task<IReadOnlyList<TrackedItem>> TrackedAsync(string? search = null, CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null)
        {
            return [];
        }

        var query = _context.Db.Item.AsNoTracking().Where(i => i.TracksStock);
        if (search?.Trim() is { Length: > 0 } term)
        {
            var pattern = SqlLike.Contains(term);
            query = query.Where(i => i.Gtin == term || EF.Functions.ILike(i.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(i.Name, pattern, SqlLike.Escape)
                                     || (i.ManufacturerNumber != null && EF.Functions.ILike(i.ManufacturerNumber, pattern, SqlLike.Escape)));
        }

        var sees = _context.SeesPurchasePrices;
        var units = await _context.UnitLabelsAsync(ct);
        var rows = await query.OrderBy(i => i.Number).ThenBy(i => i.Id)
            .Select(i => new { i.AppId, i.Number, i.Name, Category = i.Category != null ? i.Category.Name : null, i.Unit, i.PurchasePrice })
            .ToListAsync(ct);
        return [.. rows.Select(r => new TrackedItem(r.AppId, r.Number, r.Name, r.Category, units.GetValueOrDefault(r.Unit, r.Unit), sees ? r.PurchasePrice : null))];
    }

    private async Task<IReadOnlyList<ItemRef>> RefsAsync(IQueryable<Item> query, CancellationToken ct, bool keepOrder = false)
    {
        var sees = _context.SeesPurchasePrices;
        var rows = await query.AsNoTracking().Select(i => new
        {
            i.Id,
            i.AppId,
            i.Number,
            i.Name,
            i.Kind,
            i.Status,
            i.Unit,
            i.RateClass,
            i.TracksStock,
            i.Gtin,
            Category = i.Category != null ? i.Category.Name : null,
            Parent = i.Parent != null ? (Guid?)i.Parent.AppId : null,
            i.PurchasePrice,
        }).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var images = await _context.Db.ItemImage.AsNoTracking().Where(i => ids.Contains(i.ItemId) && i.IsMain)
            .Select(i => new { i.ItemId, i.FileId }).ToListAsync(ct);
        var main = images.GroupBy(i => i.ItemId).ToDictionary(g => g.Key, g => g.First().FileId);
        var units = await _context.UnitLabelsAsync(ct);
        var refs = rows.Select(r => new ItemRef(
            r.AppId, r.Number, r.Name, r.Kind, r.Status, r.Unit, r.RateClass, r.TracksStock, r.Gtin, r.Category,
            main.TryGetValue(r.Id, out var file) ? file : null, sees ? r.PurchasePrice : null)
        {
            UnitLabel = units.GetValueOrDefault(r.Unit, r.Unit),
            ParentAppId = r.Parent,
        });
        return keepOrder ? [.. refs] : [.. refs.OrderBy(r => r.Number, StringComparer.Ordinal)];
    }
}
