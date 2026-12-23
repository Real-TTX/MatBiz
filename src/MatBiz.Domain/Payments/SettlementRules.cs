using System.Text.Json.Serialization;

namespace MatBiz.Domain.Payments;

/// <summary>Where an open item stands (V-10).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SettlementState>))]
public enum SettlementState
{
    /// <summary>Nothing of it is settled.</summary>
    Open,

    /// <summary>A part is settled.</summary>
    Partial,

    /// <summary>Nothing is open any more.</summary>
    Settled,

    /// <summary>The company owes the contact: a credit note nobody used yet, or more was paid than asked for.</summary>
    Credit,
}

/// <summary>An item a payment may go to.</summary>
/// <param name="Open">What is open of it (above zero).</param>
/// <param name="Discount">The most cash discount it allows on the day of the payment; zero for none.</param>
/// <param name="Printed">The cash discount its paper says, at most <paramref name="Discount"/>; null for the same.</param>
public sealed record SettlementTarget(decimal Open, decimal Discount = 0m, decimal? Printed = null)
{
    /// <summary>The cash discount that is taken first: what the customer read.</summary>
    public decimal Usual => Math.Min(Printed ?? Discount, Discount);
}

/// <summary>What a payment settles of one item.</summary>
/// <param name="Amount">The money.</param>
/// <param name="Discount">The cash discount that goes with it: only when the item is settled completely by both.</param>
public sealed record SettlementShare(decimal Amount, decimal Discount);

/// <summary>
/// The rules of settling open items (V-10, after <c>AddPaymentAsync</c> of generation 2): an amount has two places and is above zero, an item never
/// takes more than is open of it, and money goes to the oldest item first. An item of an invoice is positive, one of a credit note negative; what is
/// said about "open" holds for both with their sign.
/// </summary>
public static class SettlementRules
{
    /// <summary>The largest amount a booking takes: far above every invoice, far below what the column holds.</summary>
    public const decimal Largest = 9_999_999_999.99m;

    /// <summary>Whether <paramref name="amount"/> is an amount of money one can book: above zero, two places, not absurd.</summary>
    public static bool IsAmount(decimal amount) => amount is > 0m and <= Largest && Rounding.Commercial(amount) == amount;

    /// <summary>
    /// Whether <paramref name="amount"/> (above zero) fits into what is open of an item: at most <paramref name="open"/> of an invoice, at most the
    /// credit of an item the company owes. An item with nothing open takes nothing.
    /// </summary>
    public static bool Fits(decimal open, decimal amount) => IsAmount(amount) && amount <= Math.Abs(open);

    /// <summary>Where an item over <paramref name="amount"/> stands with <paramref name="open"/> left of it.</summary>
    public static SettlementState StateOf(decimal amount, decimal open) =>
        open < 0m ? SettlementState.Credit
        : open == 0m ? SettlementState.Settled
        : open < amount ? SettlementState.Partial
        : SettlementState.Open;

    /// <summary>
    /// Spreads <paramref name="amount"/> over <paramref name="targets"/> in their order (the oldest due first). When it is a little less than is open,
    /// the difference is taken as cash discount as far as the items allow it, of each first what its paper says: then all of them are settled. Else the money goes from the first to the
    /// last; the item it ends at is settled with cash discount when the rest of it is within its discount, and stays partly open otherwise.
    /// </summary>
    /// <returns>One share per target (zero amounts for those the money does not reach) and what is left of the money.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is negative.</exception>
    public static (IReadOnlyList<SettlementShare> Shares, decimal Left) Spread(decimal amount, IReadOnlyList<SettlementTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        var shares = new List<SettlementShare>(targets.Count);
        var missing = targets.Sum(t => t.Open) - amount;
        if (missing > 0m && missing <= targets.Sum(t => t.Discount))
        {
            foreach (var target in targets)
            {
                var discount = Math.Min(missing, target.Usual);
                missing -= discount;
                shares.Add(new SettlementShare(target.Open - discount, discount));
            }

            // what is missing beyond the papers, where an item allows more than its own says
            for (var i = 0; i < shares.Count && missing > 0m; i++)
            {
                var more = Math.Min(missing, targets[i].Discount - shares[i].Discount);
                missing -= more;
                shares[i] = new SettlementShare(shares[i].Amount - more, shares[i].Discount + more);
            }

            return (shares, 0m);
        }

        var rest = amount;
        foreach (var target in targets)
        {
            var paid = Math.Min(rest, target.Open);
            var left = target.Open - paid;
            rest -= paid;
            shares.Add(new SettlementShare(paid, paid > 0m && left > 0m && left <= target.Discount ? left : 0m));
        }

        return (shares, rest);
    }

    /// <summary>
    /// How much of a credit note goes against its own invoice: as much as the invoice still owes, never more than the credit.
    /// </summary>
    /// <param name="invoiceOpen">What is open of the invoice.</param>
    /// <param name="creditOpen">What is open of the credit note (negative).</param>
    public static decimal OwnOffset(decimal invoiceOpen, decimal creditOpen) => invoiceOpen <= 0m || creditOpen >= 0m ? 0m : Math.Min(invoiceOpen, -creditOpen);
}
