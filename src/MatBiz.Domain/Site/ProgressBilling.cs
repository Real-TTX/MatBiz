namespace MatBiz.Domain.Site;

/// <summary>A line of an order as an invoice of its site sees it. The quantities of a deduction are negative, all of them.</summary>
/// <param name="LineId">The line.</param>
/// <param name="Ordered">What was ordered and not taken back since.</param>
/// <param name="Done">What is done; null when nobody said anything about it.</param>
/// <param name="Taken">What issued invoices have, less their credit notes.</param>
/// <param name="Drafted">What drafts of invoices have.</param>
public sealed record ProgressLine(Guid LineId, decimal Ordered, decimal? Done, decimal Taken, decimal Drafted)
{
    /// <summary>What is on invoices and drafts together.</summary>
    public decimal Billed => Taken + Drafted;
}

/// <summary>What an invoice takes of a line.</summary>
/// <param name="LineId">The line.</param>
/// <param name="Quantity">The quantity of this invoice: what is done, up to what was ordered, less what is billed.</param>
/// <param name="Excess">What is done beyond the order: it goes on the final invoice as a line of its own.</param>
public sealed record ProgressShare(Guid LineId, decimal Quantity, decimal Excess);

/// <summary>What an invoice takes of all lines (<see cref="ProgressBilling.Shares"/>).</summary>
/// <param name="Lines">What it takes, without the lines it takes nothing of.</param>
/// <param name="BelowBilled">Lines with less done than is billed: an error, an invoice before has to be corrected.</param>
/// <param name="Unknown">Lines nobody said anything about that are not billed completely.</param>
public sealed record ProgressShares(IReadOnlyList<ProgressShare> Lines, IReadOnlyList<Guid> BelowBilled, IReadOnlyList<Guid> Unknown);

/// <summary>What an invoice has of one tax case and rate, as it was billed.</summary>
/// <param name="TaxCase">The tax case.</param>
/// <param name="Percent">The rate it was billed with.</param>
/// <param name="Net">The net amount.</param>
/// <param name="Tax">The tax.</param>
public sealed record TaxShare(string TaxCase, decimal Percent, decimal Net, decimal Tax)
{
    /// <summary>Net and tax.</summary>
    public decimal Gross => Net + Tax;
}

/// <summary>An invoice of the site as it stands: what was billed less what credit notes took back.</summary>
/// <param name="Id">The invoice.</param>
/// <param name="Taxes">Its amounts per tax case and rate.</param>
/// <param name="RetentionPercent">What the customer keeps back of it.</param>
public sealed record BilledInvoice(Guid Id, IReadOnlyList<TaxShare> Taxes, decimal RetentionPercent)
{
    public decimal Net => Taxes.Sum(t => t.Net);

    public decimal Tax => Taxes.Sum(t => t.Tax);

    public decimal Gross => Taxes.Sum(t => t.Gross);

    /// <summary>What the customer keeps back.</summary>
    public decimal Retention => ProgressBilling.Retention(Gross, RetentionPercent);
}

/// <summary>The statement at the end of an invoice of a site.</summary>
/// <param name="Total">Everything billed for the site with this invoice, per tax case and rate.</param>
/// <param name="Earlier">The invoices before, each taken off once with the tax it was billed with.</param>
/// <param name="Current">This invoice.</param>
/// <param name="Retention">What the customer keeps back of this invoice.</param>
/// <param name="RetentionTotal">What the customer keeps back of all of them.</param>
/// <param name="Payable">What is to be paid of this invoice now.</param>
public sealed record ProgressStatement(IReadOnlyList<TaxShare> Total, IReadOnlyList<BilledInvoice> Earlier, BilledInvoice Current, decimal Retention, decimal RetentionTotal, decimal Payable);

/// <summary>A line of an invoice with the share of its amount that is labour.</summary>
/// <param name="TaxCase">Its tax case.</param>
/// <param name="Percent">Its rate.</param>
/// <param name="Amount">Its amount, in the price mode of the invoice.</param>
/// <param name="LabourPercent">How much of it is labour, machines and travel; null while nobody said it.</param>
public sealed record LabourLine(string TaxCase, decimal Percent, decimal Amount, decimal? LabourPercent);

/// <summary>
/// Progress and final invoices (E-07). Each one bills only what is new, so no quantity stands on two of them; the statement adds up what was billed and takes every invoice before off
/// once, with the tax it was billed with (§ 14 Abs. 5 Satz 2 UStG). A rate that changed since, a credit note or a cash discount somebody took do not touch it: what was billed stays what
/// it is.
/// <para>
/// What the customer keeps back is no reduction of the price: the invoice and its tax have the full amount (§ 10 Abs. 1 and § 13 Abs. 1 Nr. 1 Buchst. a UStG), only the payment waits.
/// When the tax on a retention of several years can be corrected before it is paid (§ 17 UStG, BFH V R 31/12) is a question for the tax adviser, not for this rule.
/// The retention is a share of the gross amount; without tax on the invoice (§ 13b UStG) that is the net amount (VOB/B § 17 Abs. 6 Nr. 1).
/// </para>
/// </summary>
public static class ProgressBilling
{
    /// <summary>What a tax adviser must confirm (package S-04).</summary>
    public static IReadOnlyList<string> ToCheck { get; } =
    [
        nameof(Retention),
        nameof(Statement),
        nameof(Labour),
        nameof(SiteRules) + "." + nameof(SiteRules.Period),
    ];

    /// <summary>What an invoice takes of <paramref name="lines"/>.</summary>
    public static ProgressShares Shares(IEnumerable<ProgressLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var (shares, below, unknown) = (new List<ProgressShare>(), new List<Guid>(), new List<Guid>());
        foreach (var line in lines)
        {
            var sign = line.Ordered < 0m ? -1m : 1m;
            var (ordered, billed) = (line.Ordered * sign, line.Billed * sign);
            if (line.Done is not { } state)
            {
                if (billed < ordered)
                {
                    unknown.Add(line.LineId);
                }

                continue;
            }

            var done = state * sign;
            var within = Math.Min(done, ordered);
            if (done < billed && within < billed)
            {
                below.Add(line.LineId);
                continue;
            }

            var share = new ProgressShare(line.LineId, Math.Max(0m, within - billed) * sign, Math.Max(0m, done - Math.Max(ordered, billed)) * sign);
            if (share.Quantity != 0m || share.Excess != 0m)
            {
                shares.Add(share);
            }
        }

        return new ProgressShares(shares, below, unknown);
    }

    /// <summary>What is done of a line at <paramref name="percent"/>, with three places.</summary>
    public static decimal DoneAt(decimal ordered, decimal percent) => Rounding.Commercial(ordered * percent / 100m, MeasureExpression.Places);

    /// <summary>What a customer keeps back of <paramref name="gross"/>.</summary>
    public static decimal Retention(decimal gross, decimal percent) => Rounding.Commercial(gross * percent / 100m);

    /// <summary>The amounts of an invoice less those of its credit notes (theirs are negative), per tax case and rate.</summary>
    public static IReadOnlyList<TaxShare> Sum(IEnumerable<TaxShare> shares)
    {
        ArgumentNullException.ThrowIfNull(shares);
        return
        [
            .. shares.GroupBy(s => (s.TaxCase, s.Percent)).Select(g => new TaxShare(g.Key.TaxCase, g.Key.Percent, g.Sum(s => s.Net), g.Sum(s => s.Tax)))
                .OrderByDescending(s => s.Percent).ThenBy(s => s.TaxCase, StringComparer.Ordinal),
        ];
    }

    /// <summary>The statement of <paramref name="current"/> after <paramref name="earlier"/>.</summary>
    /// <param name="earlier">The invoices that count, in their order; cancelled ones are not among them.</param>
    /// <param name="current">This invoice.</param>
    /// <param name="rounding">What rounding to the smallest cash amount adds to it.</param>
    public static ProgressStatement Statement(IReadOnlyList<BilledInvoice> earlier, BilledInvoice current, decimal rounding = 0m)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        ArgumentNullException.ThrowIfNull(current);
        return new ProgressStatement(
            Sum([.. earlier.SelectMany(e => e.Taxes), .. current.Taxes]),
            earlier,
            current,
            current.Retention,
            current.Retention + earlier.Sum(e => e.Retention),
            current.Gross + rounding - current.Retention);
    }

    /// <summary>
    /// The labour in an invoice for a private customer (§ 35a Abs. 3 and 5 EStG): per rate the share of the lines, taken of the amounts of the invoice, so a discount is inside. Null
    /// while the share of a line is not known: a sum without it would be wrong.
    /// </summary>
    /// <param name="lines">The item lines.</param>
    /// <param name="taxes">The amounts of the invoice.</param>
    public static IReadOnlyList<TaxShare>? Labour(IReadOnlyCollection<LabourLine> lines, IReadOnlyCollection<TaxShare> taxes)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(taxes);
        if (lines.Any(l => l.LabourPercent is null && l.Amount != 0m))
        {
            return null;
        }

        var labour = new List<TaxShare>();
        foreach (var tax in taxes)
        {
            var own = lines.Where(l => l.TaxCase == tax.TaxCase && l.Percent == tax.Percent).ToList();
            var all = own.Sum(l => l.Amount);
            var part = own.Sum(l => l.Amount * (l.LabourPercent ?? 0m) / 100m);
            if (all != 0m && part != 0m)
            {
                labour.Add(new TaxShare(tax.TaxCase, tax.Percent, Rounding.Commercial(tax.Net * part / all), Rounding.Commercial(tax.Tax * part / all)));
            }
        }

        return labour;
    }
}
