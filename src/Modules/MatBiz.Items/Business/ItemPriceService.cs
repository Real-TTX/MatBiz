using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Domain.Items;
using MatBiz.Items.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Items.Business;

/// <summary>
/// The further prices of an item (port of generation 2's <c>PricingService</c>): from a quantity on, for a price group of the module contacts
/// (only while it is on), in a period; in the price mode of the item. A change of the prices is a change of the item
/// (<see cref="ItemsModule.UpdatedEvent"/>).
/// </summary>
public sealed class ItemPriceService
{
    private readonly ItemContext _context;

    internal ItemPriceService(ItemContext context)
    {
        _context = context;
    }

    /// <summary>The further prices of an item, by group, then quantity; empty when there is no such item.</summary>
    public async Task<IReadOnlyList<ItemPriceDto>> ListAsync(Guid itemId, CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null)
        {
            return [];
        }

        _context.Demand(ItemsModule.Read);
        var rows = await _context.Db.ItemPrice.AsNoTracking().Where(p => p.ItemAppId == itemId)
            .OrderBy(p => p.PriceGroup).ThenBy(p => p.MinQuantity).ThenBy(p => p.ValidFrom).ThenBy(p => p.Id).ToListAsync(ct);
        var groups = await GroupLabelsAsync(ct);
        return [.. rows.Select(p => Dto(p, groups))];
    }

    /// <summary>Adds a further price to an item, with <see cref="ItemPriceInput.Id"/> when the caller chose one.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>invalid</c> (<c>MinQuantity</c>),
    /// <c>required</c>/<c>negative</c> (<c>Price</c>), <c>invalid</c> (<c>ValidTo</c>), <c>unknown_price_group</c>, <c>id_taken</c>.</exception>
    public async Task<ItemPriceDto> AddAsync(Guid itemId, ItemPriceInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(ItemsModule.Write);
        var items = new ItemService(_context);
        var item = await items.FindAsync(itemId, ct);
        if (input.Price is not { } amount)
        {
            throw ItemService.Error("required", "items.Error.PriceRequired", nameof(ItemPriceInput.Price));
        }

        var group = ItemService.Clean(input.PriceGroup);
        var tier = new PriceTier(input.MinQuantity ?? 1m, amount, group, input.ValidFrom, input.ValidTo);
        switch (PriceRules.Problem(tier))
        {
            case nameof(PriceTier.MinQuantity):
                throw ItemService.Error("invalid", "items.Error.MinQuantity", nameof(ItemPriceInput.MinQuantity));
            case nameof(PriceTier.Price):
                throw ItemService.Error("negative", "items.Error.Negative", nameof(ItemPriceInput.Price));
            case nameof(PriceTier.ValidTo):
                throw ItemService.Error("invalid", "items.Error.ValidTo", nameof(ItemPriceInput.ValidTo));
        }

        if (group is not null && (!_context.HasPriceGroups || !(await GroupLabelsAsync(ct)).ContainsKey(group)))
        {
            throw ItemService.Error("unknown_price_group", "items.Error.PriceGroup", nameof(ItemPriceInput.PriceGroup));
        }

        var price = new ItemPrice
        {
            AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            ItemId = item.Id,
            ItemAppId = item.AppId,
            MinQuantity = tier.MinQuantity,
            Price = tier.Price,
            PriceGroup = group,
            ValidFrom = tier.ValidFrom,
            ValidTo = tier.ValidTo,
        };
        _context.Db.ItemPrice.Add(price);
        await items.PublishChangedAsync(item, ct);
        await _context.Db.SaveChangesAsync(ct);
        return Dto(price, await GroupLabelsAsync(ct));
    }

    /// <summary>Removes a further price.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task RemoveAsync(Guid priceId, CancellationToken ct = default)
    {
        _context.Demand(ItemsModule.Write);
        _ = _context.Company;
        var price = await _context.Db.ItemPrice.FirstOrDefaultAsync(p => p.AppId == priceId, ct) ?? throw new BizException("not_found", "items.Error.PriceNotFound");
        var item = await _context.Db.Item.FirstAsync(i => i.Id == price.ItemId, ct);
        _context.Db.ItemPrice.Remove(price);
        await new ItemService(_context).PublishChangedAsync(item, ct);
        await _context.Db.SaveChangesAsync(ct);
    }

    /// <summary>The price groups (key → label) while the module contacts is on; none otherwise.</summary>
    public async Task<IReadOnlyDictionary<string, string>> GroupLabelsAsync(CancellationToken ct = default) =>
        _context.HasPriceGroups
            ? (await _context.Lookups.ValuesAsync(ItemsModule.PriceGroupList, includeInactive: true, ct)).ToDictionary(v => v.Key, v => v.Label, StringComparer.Ordinal)
            : new Dictionary<string, string>();

    private static ItemPriceDto Dto(ItemPrice p, IReadOnlyDictionary<string, string> groups) =>
        new(p.AppId, p.MinQuantity, p.Price, p.PriceGroup, p.PriceGroup is { } g ? groups.GetValueOrDefault(g, g) : null, p.ValidFrom, p.ValidTo);
}
