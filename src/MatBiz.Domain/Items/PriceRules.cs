namespace MatBiz.Domain.Items;

/// <summary>
/// A further price of an item (port of generation 2's <c>ProductPrice</c>): from a quantity on (a tier), optionally only for a price group
/// (a key of the value list <c>contacts.group</c>) and a period (both days inclusive). The price is in the price mode of the item.
/// </summary>
/// <param name="MinQuantity">The quantity from which it applies (greater than 0).</param>
/// <param name="Price">The price per unit (never negative).</param>
/// <param name="PriceGroup">The price group it is for; null for everybody.</param>
/// <param name="ValidFrom">The first day it applies; null since always.</param>
/// <param name="ValidTo">The last day it applies; null for ever.</param>
public sealed record PriceTier(decimal MinQuantity, decimal Price, string? PriceGroup = null, DateOnly? ValidFrom = null, DateOnly? ValidTo = null)
{
    /// <summary>Whether the tier applies to <paramref name="quantity"/>, <paramref name="priceGroup"/> and <paramref name="day"/>.</summary>
    public bool Fits(decimal quantity, string? priceGroup, DateOnly day) =>
        MinQuantity <= quantity
        && (PriceGroup is null || string.Equals(PriceGroup, priceGroup, StringComparison.Ordinal))
        && (ValidFrom is null || ValidFrom.Value <= day)
        && (ValidTo is null || ValidTo.Value >= day);
}

/// <summary>
/// The price of an item for a quantity, a price group and a day (port of generation 2's <c>PricingService.Resolve</c>): of the tiers that fit
/// (quantity reached, group matches or none named, day inside the period) and the base price, the lowest wins.
/// </summary>
public static class PriceRules
{
    /// <summary>The price for <paramref name="quantity"/>, <paramref name="priceGroup"/> and <paramref name="day"/>; null when there is no price at all.</summary>
    /// <param name="basePrice">The sales price of the item; null when it has none.</param>
    /// <param name="tiers">The further prices of the item.</param>
    /// <param name="quantity">The quantity of the line.</param>
    /// <param name="priceGroup">The price group of the customer; null for none.</param>
    /// <param name="day">The day of the document.</param>
    public static decimal? Resolve(decimal? basePrice, IEnumerable<PriceTier> tiers, decimal quantity, string? priceGroup, DateOnly day) =>
        Choose(basePrice, tiers, quantity, priceGroup, day).Price;

    /// <summary>
    /// Like <see cref="Resolve"/>, and which tier gave the price: null when the base price won (also when a tier is just as low).
    /// </summary>
    public static (decimal? Price, PriceTier? Tier) Choose(decimal? basePrice, IEnumerable<PriceTier> tiers, decimal quantity, string? priceGroup, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(tiers);
        var best = tiers.Where(t => t.Fits(quantity, priceGroup, day)).OrderBy(t => t.Price).FirstOrDefault();
        if (best is null || (basePrice is { } price && price <= best.Price))
        {
            return (basePrice, null);
        }

        return (best.Price, best);
    }

    /// <summary>
    /// The rules of a tier: the quantity greater than 0, the price not negative, the end not before the start. The name of the first field
    /// that breaks one (<c>MinQuantity</c>, <c>Price</c>, <c>ValidTo</c>), or null.
    /// </summary>
    public static string? Problem(PriceTier tier)
    {
        ArgumentNullException.ThrowIfNull(tier);
        if (tier.MinQuantity <= 0)
        {
            return nameof(PriceTier.MinQuantity);
        }

        if (tier.Price < 0)
        {
            return nameof(PriceTier.Price);
        }

        return tier.ValidFrom is { } from && tier.ValidTo is { } to && to < from ? nameof(PriceTier.ValidTo) : null;
    }
}
