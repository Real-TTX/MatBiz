namespace MatBiz.Domain.Stock;

/// <summary>
/// The arithmetic of a stock (W-01): quantities to three places, what is available, when an item is below its reorder level, and the moving
/// average of what it cost. Costs are never rounded to the cent here: money is rounded when it is shown.
/// </summary>
public static class StockRules
{
    /// <summary>The places of a quantity.</summary>
    public const int QuantityPlaces = 3;

    /// <summary>The places a cost per unit is kept with.</summary>
    public const int CostPlaces = 6;

    /// <summary>The largest quantity of one booking.</summary>
    public const decimal MaxQuantity = 10_000_000m;

    /// <summary>A quantity as it is kept: three places, a half away from zero.</summary>
    public static decimal Round(decimal quantity) => Rounding.Commercial(quantity, QuantityPlaces);

    /// <summary>Whether a quantity can be booked: not zero (after <see cref="Round"/>) and at most <see cref="MaxQuantity"/> either way.</summary>
    public static bool IsBookable(decimal quantity) => Round(quantity) != 0m && Math.Abs(quantity) <= MaxQuantity;

    /// <summary>What can still be promised: the stock less what is reserved. Below zero, goods are missing.</summary>
    public static decimal Available(decimal onHand, decimal reserved) => onHand - reserved;

    /// <summary>How much is missing for what is reserved (and for a stock below zero); 0 when nothing is.</summary>
    public static decimal Shortage(decimal onHand, decimal reserved) => Math.Max(0m, -Available(onHand, reserved));

    /// <summary>
    /// Whether the stock over every location is below the reorder level. Exactly at it, it is not; an item without a level never is.
    /// </summary>
    public static bool IsBelowReorderLevel(decimal onHand, decimal? reorderLevel) => reorderLevel is { } level && onHand < level;

    /// <summary>
    /// The moving average after a receipt of <paramref name="received"/> at <paramref name="unitCost"/>: the stock before it
    /// (<paramref name="onHand"/>, over every location) at the average before, the receipt at its own cost, over both quantities.
    /// <list type="bullet">
    /// <item>A receipt without a cost, and anything that is no receipt, leaves the average as it is.</item>
    /// <item>With nothing on hand, or less than nothing, there is no old value to mix in: the cost of the receipt is the new average.</item>
    /// <item>Without an average before (no receipt said what the stock cost, and the item has no purchase price to start from), the cost of the receipt
    /// is the new average too.</item>
    /// </list>
    /// </summary>
    public static decimal? Average(decimal onHand, decimal? average, decimal received, decimal? unitCost)
    {
        if (unitCost is not { } cost || received <= 0m)
        {
            return average;
        }

        return onHand <= 0m || average is not { } before
            ? RoundCost(cost)
            : RoundCost(((onHand * before) + (received * cost)) / (onHand + received));
    }

    /// <summary>
    /// The moving average after <paramref name="taken"/> goods left that had come in by mistake at <paramref name="unitCost"/>: what they brought into the
    /// value leaves with them, so a receipt that is taken back at once leaves the average as it was before. The average stays as it is when nothing is left,
    /// and when others took so much meanwhile that the rest would be worth less than nothing.
    /// </summary>
    public static decimal? AverageWithout(decimal onHand, decimal? average, decimal taken, decimal unitCost)
    {
        var left = onHand - taken;
        if (average is not { } before || taken <= 0m || left <= 0m)
        {
            return average;
        }

        var value = (onHand * before) - (taken * unitCost);
        return value < 0m ? average : RoundCost(value / left);
    }

    /// <summary>
    /// What a stock is worth at <paramref name="average"/>, not rounded; null when nobody knows what it cost. A stock below zero is worth less than
    /// nothing, so the values of the locations always add up to the value of the item.
    /// </summary>
    public static decimal? Value(decimal onHand, decimal? average) => average is { } cost ? onHand * cost : onHand == 0m ? 0m : null;

    private static decimal RoundCost(decimal cost) => Rounding.Commercial(cost, CostPlaces);
}
