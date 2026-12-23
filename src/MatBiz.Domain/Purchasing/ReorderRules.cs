using MatBiz.Domain.Stock;

namespace MatBiz.Domain.Purchasing;

/// <summary>A supplier an item can be bought from, as the proposal weighs it.</summary>
/// <param name="Id">The condition.</param>
/// <param name="Price">The net price of one unit.</param>
/// <param name="Currency">The currency of the price.</param>
/// <param name="MinQuantity">The least quantity the supplier delivers.</param>
/// <param name="LeadTimeDays">How many days the goods take.</param>
/// <param name="IsPreferred">Whether the item is bought here when nobody says otherwise.</param>
/// <param name="IsBlocked">Whether nothing is ordered from the supplier at the moment.</param>
public sealed record ReorderSource(Guid Id, decimal Price, string Currency, decimal MinQuantity, int LeadTimeDays, bool IsPreferred, bool IsBlocked = false);

/// <summary>The rules of the reorder proposal (W-03): how much of an item is ordered, and from whom.</summary>
public static class ReorderRules
{
    /// <summary>The stock an order fills up to: the target level, else the reorder level; a target below the reorder level counts as that. 0 without either.</summary>
    public static decimal Target(decimal? reorderLevel, decimal? targetLevel) => Math.Max(targetLevel ?? 0m, reorderLevel ?? 0m);

    /// <summary>
    /// How much to order: what is missing to the target after what is available (<see cref="StockRules.Available"/>) and what is on its way, orders and
    /// drafts alike; 0 when that is enough. A supplier that delivers no less than <paramref name="minQuantity"/> gets that.
    /// </summary>
    public static decimal Quantity(decimal available, decimal? reorderLevel, decimal? targetLevel, decimal onItsWay, decimal minQuantity = 0m)
    {
        var missing = StockRules.Round(Target(reorderLevel, targetLevel) - available - onItsWay);
        return missing <= 0m ? 0m : Math.Max(missing, minQuantity);
    }

    /// <summary>
    /// Where to buy: the preferred supplier, else the cheapest; null when nobody can deliver. A blocked supplier is left out. Prices in different
    /// currencies cannot be compared (MatBiz invents no rate): those in <paramref name="currency"/>, the one of the company, come first. The same price
    /// goes to who delivers sooner.
    /// </summary>
    public static ReorderSource? Choose(IEnumerable<ReorderSource> sources, string currency)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return sources.Where(s => !s.IsBlocked)
            .OrderByDescending(s => s.IsPreferred)
            .ThenByDescending(s => string.Equals(s.Currency, currency, StringComparison.OrdinalIgnoreCase))
            .ThenBy(s => s.Price)
            .ThenBy(s => s.LeadTimeDays)
            .ThenBy(s => s.Id)
            .FirstOrDefault();
    }
}
