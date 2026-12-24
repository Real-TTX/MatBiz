using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Payments;

/// <summary>An amount at one tax case and rate: of a document, or the part of a cash discount that belongs to it.</summary>
/// <param name="TaxCase">The key of the tax case (<c>TaxCases</c>).</param>
/// <param name="Percent">The rate.</param>
/// <param name="Net">The net amount.</param>
/// <param name="Tax">The tax on it.</param>
/// <param name="Gross">Both.</param>
public sealed record TaxPart(string TaxCase, decimal Percent, decimal Net, decimal Tax, decimal Gross);

/// <summary>
/// The cash discount of an invoice (V-10; W-04 takes the same rules for the input tax): until when it holds, how much it is, and how it lowers net and
/// tax of every tax case and rate.
/// </summary>
public static class CashDiscountRules
{
    /// <summary>Whether a payment of <paramref name="paid"/> may take the cash discount that ends on <paramref name="until"/> (null: there is none).</summary>
    /// <param name="paid">The day of the payment.</param>
    /// <param name="until">The last day of the discount.</param>
    /// <param name="graceDays">The days the company adds to it.</param>
    public static bool IsWithin(DateOnly paid, DateOnly? until, int graceDays = 0) => until is { } last && paid <= last.AddDays(Math.Max(0, graceDays));

    /// <summary>The cash discount of <paramref name="percent"/> on what is still open: a part that was paid without it stays as it was paid.</summary>
    public static decimal On(decimal open, decimal percent) => open <= 0m || percent <= 0m ? 0m : Math.Min(open, Rounding.Commercial(open * percent / 100m));

    /// <summary>
    /// The cash discount as the paper says it: what is left to pay is rounded like every amount to pay of the currency (CHF to 0.05), so the discount is up to
    /// two centimes more or less than <see cref="On"/>. In a currency without such a rounding both are the same.
    /// </summary>
    /// <param name="open">What is still open.</param>
    /// <param name="percent">The rate of the discount.</param>
    /// <param name="step">The smallest amount to pay of the currency (<c>TaxProfiles.CashRoundingOf</c>).</param>
    public static decimal Printed(decimal open, decimal percent, decimal step)
    {
        var discount = On(open, percent);
        return discount == 0m ? 0m : Math.Clamp(open - TaxMath.CashRound(open - discount, step), 0m, open);
    }

    /// <summary>The amounts added up per tax case and rate, in the order they come; a group that adds up to nothing is left out.</summary>
    /// <param name="parts">The amounts of several documents or bookings, each with its sign.</param>
    public static IReadOnlyList<TaxPart> Sum(IEnumerable<TaxPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return
        [
            .. parts.GroupBy(p => (p.TaxCase, p.Percent))
                .Select(g => new TaxPart(g.Key.TaxCase, g.Key.Percent, g.Sum(p => p.Net), g.Sum(p => p.Tax), g.Sum(p => p.Gross)))
                .Where(p => p.Net != 0m || p.Tax != 0m || p.Gross != 0m),
        ];
    }

    /// <summary>
    /// The part of a cash discount that goes back with a part of the invoice: of every tax case and rate as much of what was taken as goes back of its amount,
    /// so nothing is left of the discount of a rate of which nothing is left (W-04).
    /// </summary>
    /// <param name="taken">What was taken of the invoice as cash discount and is not back yet.</param>
    /// <param name="before">What stood of the invoice before.</param>
    /// <param name="back">The amounts of the document that takes back, with its own sign.</param>
    /// <param name="share">How much of that document counts, from 0 to 1: what it settles of an invoice that is still open was paid without a discount.</param>
    /// <returns>The parts with the sign of the document that takes back.</returns>
    public static IReadOnlyList<TaxPart> Back(IReadOnlyList<TaxPart> taken, IReadOnlyList<TaxPart> before, IReadOnlyList<TaxPart> back, decimal share = 1m)
    {
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(back);
        var parts = new List<TaxPart>();
        foreach (var part in Sum(back))
        {
            var (taxCase, percent) = (part.TaxCase, part.Percent);
            if (taken.FirstOrDefault(t => t.TaxCase == taxCase && t.Percent == percent) is not { Gross: not 0m } discount
                || before.FirstOrDefault(t => t.TaxCase == taxCase && t.Percent == percent) is not { Gross: not 0m } whole)
            {
                continue;
            }

            var ratio = Math.Clamp(-part.Gross / whole.Gross, 0m, 1m) * Math.Clamp(share, 0m, 1m);
            var gross = ratio == 1m ? discount.Gross : Rounding.Commercial(discount.Gross * ratio);
            if (gross != 0m)
            {
                var tax = ratio == 1m ? discount.Tax : Rounding.Commercial(gross * (discount.Tax / discount.Gross));
                parts.Add(new TaxPart(taxCase, percent, tax - gross, -tax, -gross));
            }
        }

        return parts;
    }

    /// <summary>
    /// Spreads <paramref name="discount"/> (gross) over the tax cases and rates of a document in proportion to their gross amounts and splits every part
    /// into net and tax as the document has them. The parts add up to the discount to the cent: the cents of rounding go to the largest group.
    /// </summary>
    /// <param name="taxes">The amounts of the document per tax case and rate.</param>
    /// <param name="discount">The discount; negative when one is taken back.</param>
    /// <returns>The parts in the order of <paramref name="taxes"/>, without those of nothing; empty without a discount or without amounts.</returns>
    /// <exception cref="OverflowException">The amounts are at the limit of <see cref="decimal"/>.</exception>
    public static IReadOnlyList<TaxPart> Split(IReadOnlyList<TaxPart> taxes, decimal discount)
    {
        ArgumentNullException.ThrowIfNull(taxes);
        if (discount == 0m || taxes.Count == 0)
        {
            return [];
        }

        var total = taxes.Sum(t => t.Gross);
        var shares = taxes.Select(t => total == 0m ? 0m : Rounding.Commercial(discount * (t.Gross / total))).ToList();
        var largest = 0;
        for (var i = 1; i < taxes.Count; i++)
        {
            largest = Math.Abs(taxes[i].Gross) > Math.Abs(taxes[largest].Gross) ? i : largest;
        }

        shares[largest] += discount - shares.Sum();
        var parts = new List<TaxPart>(taxes.Count);
        for (var i = 0; i < taxes.Count; i++)
        {
            if (shares[i] == 0m)
            {
                continue;
            }

            var tax = taxes[i].Gross == 0m ? 0m : Rounding.Commercial(shares[i] * (taxes[i].Tax / taxes[i].Gross));
            parts.Add(new TaxPart(taxes[i].TaxCase, taxes[i].Percent, shares[i] - tax, tax, shares[i]));
        }

        return parts;
    }
}
