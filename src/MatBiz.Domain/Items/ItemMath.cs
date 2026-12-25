using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Items;

/// <summary>The arithmetic of an item's prices: the margin and the way between a net and a gross price.</summary>
public static class ItemMath
{
    /// <summary>
    /// The margin in percent of the net sales price, to one place (a half away from zero): <c>(sales − purchase) / sales × 100</c>; null when a
    /// price is missing or the sales price is not above 0.
    /// </summary>
    public static decimal? Margin(decimal? salesNet, decimal? purchase) =>
        salesNet is > 0 && purchase is { } cost ? Rounding.Commercial((salesNet.Value - cost) / salesNet.Value * 100m, 1) : null;

    /// <summary>
    /// <paramref name="price"/> from <paramref name="from"/> into <paramref name="to"/> at <paramref name="percent"/> through <see cref="TaxMath"/>:
    /// net to gross adds the tax (<c>10.00</c> at 19 % → <c>11.90</c>), gross to net takes it out (<c>119.00</c> → <c>100.00</c>), each rounded
    /// to the cent once, at the end (<c>1.0270</c> → <c>1.22</c>). The same mode and a rate of 0 % leave the price as it is, with all its places.
    /// </summary>
    public static decimal Convert(decimal price, PriceMode from, PriceMode to, decimal percent)
    {
        if (from == to || percent == 0m)
        {
            return price;
        }

        return to == PriceMode.Gross ? TaxMath.Round(price * (100m + percent) / 100m) : TaxMath.NetOfGross(price, percent);
    }
}
