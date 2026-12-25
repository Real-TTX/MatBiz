using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Used;

/// <summary>The margin of a sale under the margin scheme and the tax in it.</summary>
/// <param name="Margin">Sales price less purchase price, never below zero. The tax is in it.</param>
/// <param name="MarginNet">The margin without the tax: what the VAT return and the revenue account count.</param>
/// <param name="MarginVat">The tax in the margin. It never stands on a document of the customer.</param>
public sealed record MarginResult(decimal Margin, decimal MarginNet, decimal MarginVat);

/// <summary>A sold line under the margin scheme as it was issued: every later entry is worked out from this one.</summary>
/// <param name="Quantity">What was sold.</param>
/// <param name="SalePrice">What the customer pays for the line, after every discount on the invoice.</param>
/// <param name="PurchasePrice">What all of it cost.</param>
/// <param name="RatePercent">The rate of the item on the day of supply.</param>
public sealed record MarginSale(decimal Quantity, decimal SalePrice, decimal PurchasePrice, decimal RatePercent);

/// <summary>What of a sold line counts at a moment, or, as a difference, what one document or booking changed.</summary>
/// <param name="Quantity">The quantity still sold.</param>
/// <param name="SalePrice">What the customer pays for it, less the cash discount.</param>
/// <param name="PurchasePrice">What it cost.</param>
/// <param name="Margin">The margin, the tax in it.</param>
/// <param name="MarginNet">The margin without the tax.</param>
/// <param name="MarginVat">The tax in the margin.</param>
public sealed record MarginAmounts(decimal Quantity, decimal SalePrice, decimal PurchasePrice, decimal Margin, decimal MarginNet, decimal MarginVat)
{
    /// <summary>Nothing.</summary>
    public static MarginAmounts Zero { get; } = new(0m, 0m, 0m, 0m, 0m, 0m);

    /// <summary>What has to be booked to get from <paramref name="before"/> to this.</summary>
    public MarginAmounts Less(MarginAmounts before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return new MarginAmounts(
            Quantity - before.Quantity,
            SalePrice - before.SalePrice,
            PurchasePrice - before.PurchasePrice,
            Margin - before.Margin,
            MarginNet - before.MarginNet,
            MarginVat - before.MarginVat);
    }

    /// <summary>Both together.</summary>
    public MarginAmounts Plus(MarginAmounts other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Less(Zero.Less(other));
    }
}

/// <summary>
/// The margin scheme for used goods (§ 25a UStG): every piece on its own, a loss counts as zero and is never set off against another piece. To be checked by a
/// tax adviser (S-04): the rule itself, and that a cash discount lowers the sales price. The total margin of a period and waiving the scheme do not exist here.
/// </summary>
public static class MarginScheme
{
    /// <summary>The margin of a piece sold for <paramref name="salePrice"/> that cost <paramref name="purchasePrice"/>, with the tax of <paramref name="ratePercent"/> in it.</summary>
    public static MarginResult Compute(decimal salePrice, decimal purchasePrice, decimal ratePercent)
    {
        var margin = TaxMath.Round(Math.Max(0m, salePrice - purchasePrice));
        var net = TaxMath.NetOfGross(margin, ratePercent);
        return new MarginResult(margin, net, margin - net);
    }

    /// <summary>
    /// What of <paramref name="sale"/> counts while <paramref name="quantityLeft"/> of it is still sold and the customer took <paramref name="cashDiscount"/>
    /// off it. Without a cash discount it is the share of the margin of the invoice, never a newly computed one; with nothing left it is zero, whatever was
    /// discounted. It depends on what is so, not on the order in which it became so: a document books the difference of two such states, and the entries of a
    /// line that was taken back completely add up to zero, to the cent.
    /// </summary>
    public static MarginAmounts State(MarginSale sale, decimal quantityLeft, decimal cashDiscount = 0m)
    {
        ArgumentNullException.ThrowIfNull(sale);
        if (quantityLeft == 0m || sale.Quantity == 0m)
        {
            return MarginAmounts.Zero;
        }

        var share = quantityLeft / sale.Quantity;
        var price = TaxMath.Round(sale.SalePrice * share);
        var cost = TaxMath.Round(sale.PurchasePrice * share);
        if (cashDiscount != 0m)
        {
            var lowered = Compute(price - cashDiscount, cost, sale.RatePercent);
            return new MarginAmounts(quantityLeft, price - cashDiscount, cost, lowered.Margin, lowered.MarginNet, lowered.MarginVat);
        }

        var sold = Compute(sale.SalePrice, sale.PurchasePrice, sale.RatePercent);
        var margin = TaxMath.Round(sold.Margin * share);
        var vat = TaxMath.Round(sold.MarginVat * share);
        return new MarginAmounts(quantityLeft, price, cost, margin, margin - vat, vat);
    }
}
