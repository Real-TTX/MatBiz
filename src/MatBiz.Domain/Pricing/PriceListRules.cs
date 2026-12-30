using MatBiz.Domain.Items;

namespace MatBiz.Domain.Pricing;

/// <summary>A price of an item on a price list from a quantity on.</summary>
/// <param name="MinQuantity">The quantity from which it applies (greater than 0).</param>
/// <param name="Price">The price of one unit in the price mode of the list (never negative).</param>
public sealed record PriceStep(decimal MinQuantity, decimal Price);

/// <summary>A price list as it applies to one customer and one item.</summary>
/// <param name="Id">The list.</param>
/// <param name="Code">Its short name; it decides between two lists of the same rank.</param>
/// <param name="IsForContact">Assigned to the contact itself, not to its group.</param>
/// <param name="Rank">The place among the lists of the same kind of assignment; the smallest comes first.</param>
/// <param name="PriceMode">Whether its prices are net or gross.</param>
/// <param name="Steps">Its prices of the item.</param>
public sealed record AssignedPriceList(Guid Id, string Code, bool IsForContact, int Rank, PriceMode PriceMode, IReadOnlyList<PriceStep> Steps)
{
    /// <summary>Whether it is in use.</summary>
    public bool IsActive { get; init; } = true;

    /// <summary>The first day it applies; null since always.</summary>
    public DateOnly? ValidFrom { get; init; }

    /// <summary>The last day it applies; null for ever.</summary>
    public DateOnly? ValidTo { get; init; }

    /// <summary>What it takes off the item's own price where it has no price; null for nothing.</summary>
    public decimal? DiscountPercent { get; init; }

    /// <summary>Whether it applies on <paramref name="day"/>.</summary>
    public bool Applies(DateOnly day) => IsActive && (ValidFrom is null || ValidFrom <= day) && (ValidTo is null || ValidTo >= day);
}

/// <summary>What a price list gives for a quantity on a day.</summary>
/// <param name="List">The list.</param>
/// <param name="Price">The price of one unit in the price mode asked for.</param>
/// <param name="Step">The price of the list it comes from; null when it is the discount of the list on the item's own price.</param>
public sealed record PriceListPrice(AssignedPriceList List, decimal Price, PriceStep? Step);

/// <summary>
/// Which of a customer's price lists gives the price of an item (E-15). Only active lists inside their period count; a list of the contact comes before one of its
/// group, then the rank decides. In a list the price with the largest quantity reached applies, else the discount of the list on the item's own price; a list
/// with neither leaves it to the next one. Whether the price also holds against a lower price of the item is not decided here (<c>doc.priceRule</c>).
/// </summary>
public static class PriceListRules
{
    /// <summary>The most a list takes off, in percent.</summary>
    public const decimal MaxPercent = 100m;

    /// <summary>The largest surcharge of a copy, in percent.</summary>
    public const decimal MaxSurcharge = 1000m;

    /// <summary>The price of the customer's lists; null when none of them has one.</summary>
    /// <param name="lists">The lists of the customer and of its group, with their prices of the item.</param>
    /// <param name="itemPrice">The item's own price for the quantity in the mode <paramref name="mode"/>; null when it has none, or when a discount does not count here.</param>
    /// <param name="quantity">The quantity; one below 0 (goods taken back) has the price of the same quantity sold.</param>
    /// <param name="day">The day of the document.</param>
    /// <param name="mode">Whether the price is asked for net or gross.</param>
    /// <param name="percent">The tax rate between net and gross; null when there is none: a list in the other mode then gives no price.</param>
    public static PriceListPrice? Resolve(IEnumerable<AssignedPriceList> lists, decimal? itemPrice, decimal quantity, DateOnly day, PriceMode mode, decimal? percent)
    {
        ArgumentNullException.ThrowIfNull(lists);
        var reached = Math.Abs(quantity);
        foreach (var list in lists.Where(l => l.Applies(day)).OrderByDescending(l => l.IsForContact).ThenBy(l => l.Rank).ThenBy(l => l.Code, StringComparer.Ordinal))
        {
            if (list.Steps.Where(s => s.MinQuantity <= reached).MaxBy(s => s.MinQuantity) is { } step)
            {
                if (list.PriceMode == mode)
                {
                    return new PriceListPrice(list, step.Price, step);
                }

                // without a rate the agreed price is not known in this mode: another list must not speak for it
                return percent is { } rate ? new PriceListPrice(list, ItemMath.Convert(step.Price, list.PriceMode, mode, rate), step) : null;
            }

            if (list.DiscountPercent is > 0m and { } discount && itemPrice is { } own)
            {
                return new PriceListPrice(list, Adjust(own, -discount), null);
            }
        }

        return null;
    }

    /// <summary>
    /// <paramref name="price"/> with a surcharge (or, below 0, a deduction) of <paramref name="percent"/>, rounded once: to the cent, or to four places when the price
    /// itself has more than two (<c>9.99</c> + 5 % → <c>10.49</c>, <c>0.0125</c> + 10 % → <c>0.0138</c>).
    /// </summary>
    public static decimal Adjust(decimal price, decimal percent) =>
        Rounding.Commercial(price * (100m + percent) / 100m, decimal.Round(price, 2) == price ? 2 : 4);
}
