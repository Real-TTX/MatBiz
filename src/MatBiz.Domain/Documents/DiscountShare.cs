namespace MatBiz.Domain.Documents;

/// <summary>A line of a document with a discount as an amount, and how much of it the documents made from it (or its counter documents) have.</summary>
/// <param name="Quantity">The quantity of the line.</param>
/// <param name="UnitPrice">Its price.</param>
/// <param name="DiscountPercent">Its own discount in percent.</param>
/// <param name="Taken">What all those documents have of it, the document at hand included, with the sign of the line.</param>
/// <param name="Now">What the document at hand has of it, with the sign of the line.</param>
/// <param name="Countered">What counter documents took back of it, drafts too, with the other sign.</param>
/// <param name="CounterDrafted">The part of <paramref name="Countered"/> that only drafts take back.</param>
public sealed record DiscountLine(decimal Quantity, decimal UnitPrice, decimal DiscountPercent, decimal Taken, decimal Now, decimal Countered = 0m, decimal CounterDrafted = 0m)
{
    internal decimal Value(decimal quantity) => DocumentMath.LineAmount(quantity, UnitPrice, DiscountPercent);
}

/// <summary>
/// The share of a discount as an amount (V-04) that goes to a document made from one document, or back with its counter document. One rule for
/// both: the pieces taken so far carry the discount by their value, less what the documents before have of it. So a cent of rounding goes to
/// the next document instead of piling up, the last one takes what is left, and a deduction carries its share with the other sign, which keeps
/// every rate as it was charged. A discount in percent needs none of this, and documents with an amount are never merged.
/// </summary>
/// <remarks>
/// Pieces and money come from the same documents. The amount of an issued counter document counts as it stands; a draft may be turned around by
/// hand or be there twice, so for it counts the value of the pieces the ledger grants it, never the amount it says. A draft of another successor
/// counts with its pieces and its amount, but with neither when it is wrong: ask <see cref="DocumentLedger.ForDiscount"/> for both.
/// </remarks>
public static class DiscountShare
{
    /// <summary>
    /// The discount of a counter document (with the other sign), <paramref name="others"/> being that of the other issued counter documents.
    /// Drafts count neither there nor in <see cref="DiscountLine.Taken"/>: each is worked out again at its own issue.
    /// </summary>
    /// <exception cref="OverflowException">The amounts are at the limit of <see cref="decimal"/>.</exception>
    public static decimal OfCounter(decimal discount, IReadOnlyCollection<DiscountLine> lines, decimal others)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return -SoFar(discount, lines, 0m) - others;
    }

    /// <summary>
    /// The discount of a successor. A discount changed by hand on a document before may have used up more than its share: then the successor
    /// has none, never one that goes the other way than its lines.
    /// </summary>
    /// <param name="discount">The discount of the source.</param>
    /// <param name="lines">The item lines of the source.</param>
    /// <param name="countered">What issued counter documents of the source took back of the discount, with the other sign.</param>
    /// <param name="granted">The discount on the documents made from the source before, less what their counter documents took back.</param>
    /// <exception cref="OverflowException">The amounts are at the limit of <see cref="decimal"/>.</exception>
    public static decimal OfSuccessor(decimal discount, IReadOnlyCollection<DiscountLine> lines, decimal countered, decimal granted)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var drafted = ByValue(discount, lines.Sum(l => l.Value(l.CounterDrafted)), lines.Sum(l => l.Value(l.Quantity)));
        var share = SoFar(discount, lines, countered + drafted) - granted;
        var direction = Math.Sign(lines.Sum(l => l.Value(l.Now))) * Math.Sign(lines.Sum(l => l.Value(l.Quantity)));
        return Math.Sign(share) == -Math.Sign(discount) * (direction == 0 ? 1 : direction) ? 0m : share;
    }

    /// <summary>The part of <paramref name="discount"/> for lines worth <paramref name="value"/> of <paramref name="total"/>.</summary>
    /// <exception cref="OverflowException">The amounts are at the limit of <see cref="decimal"/>.</exception>
    public static decimal ByValue(decimal discount, decimal value, decimal total) => total == 0m ? 0m : Rounding.Commercial(discount * (value / total), 2);

    /// <summary>The discount of everything taken so far: all that is left of it when nothing is left of the lines, else by value.</summary>
    private static decimal SoFar(decimal discount, IReadOnlyCollection<DiscountLine> lines, decimal countered) =>
        lines.All(l => l.Taken == l.Quantity + l.Countered)
            ? discount + countered
            : ByValue(discount, lines.Sum(l => l.Value(l.Taken)), lines.Sum(l => l.Value(l.Quantity)));
}
