using System.Text.Json.Serialization;

namespace MatBiz.Domain.Purchasing;

/// <summary>What the comparison of a line of a supplier invoice with its purchase order and the goods that came says (W-04).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InvoiceMatchResult>))]
public enum InvoiceMatchResult
{
    /// <summary>Quantity and price are right.</summary>
    Ok,

    /// <summary>The price is further from the order than the tolerance.</summary>
    PriceDeviation,

    /// <summary>More is billed (over all invoices) than came; on a credit note more is given back than was billed.</summary>
    QuantityDeviation,

    /// <summary>Nothing of it came yet.</summary>
    NotReceived,

    /// <summary>The line is for no order.</summary>
    NoOrder,
}

/// <summary>What the rules need to know of a line. The quantities of a credit note are negative.</summary>
public sealed record InvoiceMatchFacts
{
    /// <summary>What this document bills of the line of the order, all its lines for it together.</summary>
    public decimal Quantity { get; init; }

    /// <summary>What other approved documents billed of it, credit notes taken off.</summary>
    public decimal BilledBefore { get; init; }

    /// <summary>What came of it, less what went back.</summary>
    public decimal Received { get; init; }

    /// <summary>The net price of a unit on the invoice, after every discount.</summary>
    public decimal UnitPrice { get; init; }

    /// <summary>The net price of a unit on the order, after every discount; null when it cannot be compared (another currency).</summary>
    public decimal? OrderPrice { get; init; }
}

/// <summary>
/// The three-way match (W-04): what is billed, over all invoices, is at most what came, and the price is the agreed one within the tolerance of the company.
/// Pure: the service brings the facts.
/// </summary>
public static class InvoiceMatchRules
{
    /// <summary>What a line may differ by through rounding alone, whatever the tolerance: both prices are shares of amounts rounded to the cent …</summary>
    private const decimal Cents = 0.02m;

    /// <summary>… and cut to four places for one unit.</summary>
    private const decimal Place = 0.0001m;

    /// <summary>Compares a line with its order.</summary>
    /// <param name="facts">What is known; null for a line without an order.</param>
    /// <param name="priceTolerancePercent">How far the price may be from the order, in percent of it (both ways); below zero counts as zero.</param>
    /// <param name="quantityTolerance">How much more than what came may be billed, in units; below zero counts as zero.</param>
    /// <returns>The gravest finding: nothing came, then the quantity, then the price.</returns>
    public static InvoiceMatchResult Check(InvoiceMatchFacts? facts, decimal priceTolerancePercent, decimal quantityTolerance)
    {
        if (facts is null)
        {
            return InvoiceMatchResult.NoOrder;
        }

        var tolerance = Math.Max(0m, quantityTolerance);
        var billed = facts.BilledBefore + facts.Quantity;
        if (facts.Quantity < 0m)
        {
            // a credit note takes back at most what was billed; its price is what the supplier gives back, not what was agreed
            return billed < -tolerance ? InvoiceMatchResult.QuantityDeviation : InvoiceMatchResult.Ok;
        }

        if (facts.Quantity > 0m && facts.Received <= 0m)
        {
            return InvoiceMatchResult.NotReceived;
        }

        if (facts.Quantity > 0m && billed > facts.Received + tolerance)
        {
            return InvoiceMatchResult.QuantityDeviation;
        }

        return facts.Quantity > 0m && facts.OrderPrice is { } agreed && !PriceFits(facts.UnitPrice, agreed, facts.Quantity, priceTolerancePercent)
            ? InvoiceMatchResult.PriceDeviation
            : InvoiceMatchResult.Ok;
    }

    /// <summary>
    /// Whether <paramref name="price"/> is within <paramref name="tolerancePercent"/> of <paramref name="agreed"/>. What rounding can make of
    /// <paramref name="quantity"/> units never counts; half a cent on ten thousand screws does.
    /// </summary>
    public static bool PriceFits(decimal price, decimal agreed, decimal quantity, decimal tolerancePercent)
    {
        var difference = Math.Abs(price - agreed);
        return difference * Math.Abs(quantity) <= Cents + (Math.Abs(quantity) * Place)
            || difference * 100m <= Math.Abs(agreed) * Math.Max(0m, tolerancePercent);
    }

    /// <summary>Whether <paramref name="result"/> keeps an invoice from being approved without a reason.</summary>
    /// <param name="result">The result of a line.</param>
    /// <param name="hasOrder">Whether the invoice is for an order (another line is, or it names one): a bill for something nobody orders (rent) deviates from nothing.</param>
    public static bool IsDeviation(InvoiceMatchResult result, bool hasOrder) =>
        result is InvoiceMatchResult.PriceDeviation or InvoiceMatchResult.QuantityDeviation or InvoiceMatchResult.NotReceived
        || (result == InvoiceMatchResult.NoOrder && hasOrder);
}
