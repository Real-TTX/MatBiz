using MatBill.Domain.Billing;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Documents;

/// <summary>The amount of one line of a document for the totals: its tax decision and its amount (net or gross, as the document's <see cref="PriceMode"/>).</summary>
/// <param name="Decision">The tax decision of the line (<see cref="TaxEngine.Decide"/>).</param>
/// <param name="Amount">The amount of the line (<see cref="DocumentMath.LineAmount"/>).</param>
public sealed record DocumentAmount(TaxDecision Decision, decimal Amount);

/// <summary>
/// The discount of a whole document: a percent of every tax group or an amount spread over the groups. Only one of the two applies to a
/// document; both set is a programming error (the document core refuses such an input before).
/// </summary>
/// <param name="Percent">The percent (10 for 10 %), or null.</param>
/// <param name="Amount">The amount in the document's price mode, or null.</param>
public sealed record DocumentDiscount(decimal? Percent, decimal? Amount)
{
    /// <summary>No discount.</summary>
    public static DocumentDiscount None { get; } = new(null, null);

    /// <summary>A discount of <paramref name="percent"/> %.</summary>
    public static DocumentDiscount OfPercent(decimal percent) => new(percent, null);

    /// <summary>A discount of <paramref name="amount"/>.</summary>
    public static DocumentDiscount OfAmount(decimal amount) => new(null, amount);

    /// <summary>Whether the discount takes nothing off.</summary>
    public bool IsNone => (Percent ?? 0m) == 0m && (Amount ?? 0m) == 0m;
}

/// <summary>
/// The totals of a document. <see cref="LinesTotal"/> and <see cref="Discount"/> are in the price mode of the document (net or gross);
/// <see cref="Net"/>, <see cref="Tax"/> and <see cref="Gross"/> are the sums of the <see cref="TaxLines"/>.
/// </summary>
/// <param name="LinesTotal">The sum of the amounts of the lines.</param>
/// <param name="Discount">What the discount of the document took off (the sum of its parts per tax group).</param>
/// <param name="Net">The net total.</param>
/// <param name="Tax">The tax shown on the document.</param>
/// <param name="Gross">The gross total.</param>
/// <param name="TaxLines">One line per tax case and rate (<see cref="TaxMath.Breakdown"/>).</param>
public sealed record DocumentTotals(decimal LinesTotal, decimal Discount, decimal Net, decimal Tax, decimal Gross, IReadOnlyList<TaxLine> TaxLines)
{
    /// <summary>The totals of a document without lines.</summary>
    public static DocumentTotals Empty { get; } = new(0m, 0m, 0m, 0m, 0m, []);

    /// <summary>
    /// What the rounding of the amount to pay adds to <see cref="Gross"/> (X-04: CHF to 0.05, <see cref="TaxProfile.CashRounding"/>); 0 where
    /// the smallest amount is 0.01. EN 16931 calls it the rounding amount (BT-114).
    /// </summary>
    public decimal Rounding { get; init; }

    /// <summary>What was paid before, as the partner states it on its own paper (BT-113, W-04); 0 on every document of the company.</summary>
    public decimal Prepaid { get; init; }

    /// <summary>The amount to pay: <see cref="Gross"/> plus <see cref="Rounding"/> less <see cref="Prepaid"/> (BT-115).</summary>
    public decimal Payable => Gross + Rounding - Prepaid;
}

/// <summary>
/// The arithmetic of a document (V-04): the amount of a line and the totals with discount and tax. Two places, a half away from zero
/// (<see cref="InvoiceMath.Round"/> of MatBill.Domain); the tax is worked out once per tax group on its reduced sum (<see cref="TaxMath"/>).
/// </summary>
public static class DocumentMath
{
    /// <summary>
    /// The amount of a line: <c>Round(quantity × unitPrice × (100 − discountPercent) / 100)</c> (the formula of generation 2). It is net or
    /// gross as the price mode of the document. A line of text has no amount.
    /// </summary>
    public static decimal LineAmount(decimal quantity, decimal unitPrice, decimal discountPercent = 0m)
        => InvoiceMath.Round(quantity * unitPrice * (100m - discountPercent) / 100m);

    /// <summary>The due date: the document date plus the days of the payment term (<see cref="InvoiceMath.DueDate"/>).</summary>
    public static DateOnly DueDate(DateOnly documentDate, int paymentTermDays) => InvoiceMath.DueDate(documentDate, paymentTermDays);

    /// <summary>
    /// The totals of <paramref name="lines"/>:
    /// <list type="number">
    /// <item>the amounts are summed per group of tax case and rate;</item>
    /// <item>the discount of the document comes off each group: a percent as <c>Round(sum × percent / 100)</c>; an amount spread as
    /// <c>Round(amount × sum / total)</c>, and the group with the largest sum takes the rest, so the parts give exactly the amount;</item>
    /// <item><see cref="TaxMath.Breakdown"/> over the reduced sums: the tax once per group, in the order of the rates and the cases' <c>Sort</c>;</item>
    /// <item>net, tax and gross are the sums of the tax lines.</item>
    /// </list>
    /// </summary>
    /// <param name="lines">The lines with an amount (lines of text are left out by the caller).</param>
    /// <param name="priceMode">Whether the amounts are net or gross.</param>
    /// <param name="discount">The discount of the document; null for none.</param>
    /// <param name="profile">The tax profile for the order of the tax lines; null orders cases of the same rate by their key.</param>
    /// <exception cref="ArgumentException">The discount names both a percent and an amount.</exception>
    public static DocumentTotals Totals(IEnumerable<DocumentAmount> lines, PriceMode priceMode, DocumentDiscount? discount = null, TaxProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        discount ??= DocumentDiscount.None;
        if ((discount.Percent ?? 0m) != 0m && (discount.Amount ?? 0m) != 0m)
        {
            throw new ArgumentException("A document has a discount in percent or as an amount, never both.", nameof(discount));
        }

        var groups = lines
            .GroupBy(l => (l.Decision.CaseKey, l.Decision.Percent))
            .Select(g => new Group(g.First().Decision, g.Sum(l => l.Amount)))
            .ToList();
        if (groups.Count == 0)
        {
            return DocumentTotals.Empty;
        }

        var linesTotal = groups.Sum(g => g.Sum);
        var parts = DiscountParts(groups, discount);
        var reduced = groups.Select((g, i) => (g.Decision, g.Sum - parts[i])).ToList();
        var taxLines = TaxMath.Breakdown(reduced, priceMode, profile);
        var gross = taxLines.Sum(t => t.Gross);
        return new DocumentTotals(
            linesTotal,
            parts.Sum(),
            taxLines.Sum(t => t.Net),
            taxLines.Sum(t => t.Tax),
            gross,
            taxLines)
        {
            Rounding = PayableRounding(gross, profile?.CashRounding ?? 0.01m),
        };
    }

    /// <summary>
    /// What rounding <paramref name="gross"/> to the smallest cash amount <paramref name="cashRounding"/> adds (X-04): the tax stays as it is,
    /// only the amount to pay is rounded (CHF: 1'234.32 → 1'234.30, rounding −0.02).
    /// </summary>
    public static decimal PayableRounding(decimal gross, decimal cashRounding) => TaxMath.CashRound(gross, cashRounding) - gross;

    /// <summary>
    /// The net amount of each line of one tax group (V-09): its share of <paramref name="net"/>, the net amount of the group after the discount of the
    /// document, by its amount. To the cent; the line with the largest amount takes the rest, so the parts add up to <paramref name="net"/>. Amounts
    /// that nearly cancel each other out give no usable share: then each line counts on its own, without its tax when the prices are gross.
    /// </summary>
    /// <param name="net">The net amount of the group.</param>
    /// <param name="amounts">The amounts of its lines (<see cref="LineAmount"/>).</param>
    /// <param name="priceMode">Whether the amounts are net or gross.</param>
    /// <param name="percent">The rate of the group.</param>
    public static IReadOnlyList<decimal> SpreadNet(decimal net, IReadOnlyList<decimal> amounts, PriceMode priceMode, decimal percent)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        if (amounts.Count == 0)
        {
            return [];
        }

        var total = amounts.Sum();
        var shared = Math.Abs(total) * 100m > amounts.Sum(Math.Abs);
        decimal Own(decimal amount) => priceMode == PriceMode.Gross ? amount * 100m / (100m + percent) : amount;
        var parts = amounts.Select(a => InvoiceMath.Round(shared ? a * net / total : Own(a))).ToArray();
        var largest = 0;
        for (var i = 1; i < amounts.Count; i++)
        {
            if (Math.Abs(amounts[i]) > Math.Abs(amounts[largest]))
            {
                largest = i;
            }
        }

        parts[largest] += net - parts.Sum();
        return parts;
    }

    /// <summary>What the discount takes off each group, in the order of <paramref name="groups"/>.</summary>
    private static decimal[] DiscountParts(List<Group> groups, DocumentDiscount discount)
    {
        var parts = new decimal[groups.Count];
        if (discount.Percent is { } percent && percent != 0m)
        {
            for (var i = 0; i < groups.Count; i++)
            {
                parts[i] = InvoiceMath.Round(groups[i].Sum * percent / 100m);
            }

            return parts;
        }

        if (discount.Amount is not { } amount || amount == 0m)
        {
            return parts;
        }

        // the largest group (by its sum, then the higher rate, then the key) takes the rest
        var largest = groups
            .Select((g, i) => (g, i))
            .OrderByDescending(x => Math.Abs(x.g.Sum))
            .ThenByDescending(x => x.g.Decision.Percent)
            .ThenBy(x => x.g.Decision.CaseKey, StringComparer.Ordinal)
            .First().i;
        var total = groups.Sum(g => g.Sum);
        var spread = 0m;
        for (var i = 0; i < groups.Count; i++)
        {
            if (i == largest || total == 0m)
            {
                continue;
            }

            parts[i] = InvoiceMath.Round(amount * groups[i].Sum / total);
            spread += parts[i];
        }

        parts[largest] = amount - spread;
        return parts;
    }

    private sealed record Group(TaxDecision Decision, decimal Sum);
}

/// <summary>
/// The cash discount (Skonto) of a document: <c>Round(gross × percent / 100)</c> off when paid until <see cref="Until"/> (the document date
/// plus the days of the discount). The due date without discount is <see cref="DocumentMath.DueDate"/>.
/// </summary>
/// <param name="Amount">What the discount takes off.</param>
/// <param name="Payable">What is to be paid with the discount.</param>
/// <param name="Until">The last day the discount applies.</param>
public sealed record CashDiscount(decimal Amount, decimal Payable, DateOnly Until)
{
    /// <summary>The cash discount of <paramref name="percent"/> % on <paramref name="gross"/> for <paramref name="days"/> days from <paramref name="documentDate"/>.</summary>
    public static CashDiscount Of(decimal gross, decimal percent, int days, DateOnly documentDate)
    {
        var amount = percent > 0m ? InvoiceMath.Round(gross * percent / 100m) : 0m;
        return new CashDiscount(amount, gross - amount, documentDate.AddDays(Math.Max(0, days)));
    }
}
