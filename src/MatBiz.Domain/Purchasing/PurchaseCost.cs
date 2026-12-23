using MatBiz.Domain.Stock;

namespace MatBiz.Domain.Purchasing;

/// <summary>What a unit of a purchase order costs (W-03): the value the stock books the goods in with.</summary>
public static class PurchaseCost
{
    /// <summary>
    /// The net price of one unit after the discount of its line and its share of the discount of the whole order, six places
    /// (<see cref="StockRules.CostPlaces"/>). It is worked out from the price, not from the rounded amount of the line, so a part of the goods costs per
    /// unit what all of them cost.
    /// </summary>
    /// <param name="unitPrice">The price of one unit as the order has it.</param>
    /// <param name="discountPercent">The discount of the line.</param>
    /// <param name="mode">Whether the prices of the order are net or gross.</param>
    /// <param name="taxPercent">The tax of the line: it is taken out of a gross price.</param>
    /// <param name="linesTotal">The sum of the lines before the discount of the order.</param>
    /// <param name="discount">The discount of the order, an amount in the same mode.</param>
    public static decimal PerUnit(decimal unitPrice, decimal discountPercent, PriceMode mode, decimal taxPercent, decimal linesTotal, decimal discount)
    {
        var price = unitPrice * (100m - discountPercent) / 100m;
        if (linesTotal != 0m)
        {
            price = price * (linesTotal - discount) / linesTotal;
        }

        if (mode == PriceMode.Gross)
        {
            price = price * 100m / (100m + taxPercent);
        }

        return Rounding.Commercial(price, StockRules.CostPlaces);
    }
}
