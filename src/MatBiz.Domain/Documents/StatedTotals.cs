using System.Text.Json.Serialization;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Documents;

/// <summary>What a partner wrote as net and tax of one tax case and rate on its own paper (W-04).</summary>
/// <param name="TaxCase">The key of our tax case.</param>
/// <param name="Percent">The rate of our decision (for a tax the buyer owes itself the rate it owes, not the zero on the paper).</param>
/// <param name="Net">The net amount.</param>
/// <param name="Tax">The tax on the paper.</param>
public sealed record StatedTax(string TaxCase, decimal Percent, decimal Net, decimal Tax);

/// <summary>How the amounts of a partner fit what its lines give. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StatedFit>))]
public enum StatedFit
{
    /// <summary>The same to the cent.</summary>
    Exact,

    /// <summary>Within <see cref="StatedTotals.Tolerance"/>: rounded in another way. The partner's amounts are the document's.</summary>
    Rounded,

    /// <summary>Further apart. The partner's net and tax are the document's all the same, because it said both for every rate.</summary>
    Differs,

    /// <summary>
    /// Further apart, and the partner's amounts say nothing about net and tax of the rates the lines have: the document has what its lines give until a person
    /// puts lines or amounts right.
    /// </summary>
    Unusable,
}

/// <summary>The totals of a document as its partner stated them and how they fit (<see cref="StatedTotals.Apply"/>).</summary>
/// <param name="Totals">The totals of the document.</param>
/// <param name="Fit">How the partner's amounts fit the lines.</param>
/// <param name="Difference">The partner's gross less that of the lines.</param>
public sealed record StatedResult(DocumentTotals Totals, StatedFit Fit, decimal Difference);

/// <summary>
/// The amounts of a paper somebody else wrote (W-04: the invoice of a supplier). They are what is paid and booked, whatever our own arithmetic says: it rounds
/// per tax group, others round per line. Differences are named, never changed in silence.
/// </summary>
/// <param name="Taxes">Net and tax per tax case and rate (an e-invoice says them); empty when only the total is known.</param>
/// <param name="Gross">The total with tax, when <paramref name="Taxes"/> are not known; null when nothing is.</param>
/// <param name="Rounding">What the partner rounded the amount to pay by (BT-114).</param>
/// <param name="Prepaid">What was paid before (BT-113).</param>
public sealed record StatedTotals(IReadOnlyList<StatedTax> Taxes, decimal? Gross = null, decimal Rounding = 0m, decimal Prepaid = 0m)
{
    /// <summary>What two ways of rounding may differ by.</summary>
    public const decimal Tolerance = 0.02m;

    /// <summary>The total with tax the partner stated; null when it stated none.</summary>
    [JsonIgnore]
    public decimal? StatedGross => Taxes.Count > 0 ? Taxes.Sum(t => t.Net + t.Tax) : Gross;

    /// <summary>
    /// The totals of a document whose lines give <paramref name="computed"/> and whose partner stated <paramref name="stated"/>:
    /// <list type="bullet">
    /// <item>net and tax for exactly the cases and rates of the lines: those are the document's; a tax the buyer owes itself is worked out on the stated net;</item>
    /// <item>only a total (or amounts for other cases than the lines have): a difference within <see cref="Tolerance"/> goes to the tax of the largest group with
    /// tax, so the total is the partner's; a larger one leaves what the lines give (<see cref="StatedFit.Unusable"/>).</item>
    /// </list>
    /// The rounding and what was paid before are always the partner's.
    /// </summary>
    public static StatedResult Apply(DocumentTotals computed, StatedTotals stated)
    {
        ArgumentNullException.ThrowIfNull(computed);
        ArgumentNullException.ThrowIfNull(stated);
        var own = computed with { Rounding = stated.Rounding, Prepaid = stated.Prepaid };
        if (stated.StatedGross is not { } gross)
        {
            return new StatedResult(own, StatedFit.Exact, 0m);
        }

        var difference = gross - computed.Gross;
        var groups = stated.Taxes.GroupBy(t => (t.TaxCase, t.Percent)).ToDictionary(g => g.Key, g => (Net: g.Sum(t => t.Net), Tax: g.Sum(t => t.Tax)));
        if (groups.Count > 0 && groups.Count == computed.TaxLines.Count && computed.TaxLines.All(l => groups.ContainsKey((l.CaseKey, l.Percent))))
        {
            var lines = computed.TaxLines.Select(l => With(l, groups[(l.CaseKey, l.Percent)].Net, groups[(l.CaseKey, l.Percent)].Tax)).ToList();
            var worst = lines.Zip(computed.TaxLines, (a, b) => Math.Max(Math.Abs(a.Net - b.Net), Math.Abs(a.Tax - b.Tax))).Max();
            return new StatedResult(Of(own, lines), worst == 0m ? StatedFit.Exact : worst <= Tolerance ? StatedFit.Rounded : StatedFit.Differs, difference);
        }

        if (difference == 0m)
        {
            return new StatedResult(own, StatedFit.Exact, 0m);
        }

        if (Math.Abs(difference) > Tolerance || computed.TaxLines.Count == 0)
        {
            return new StatedResult(own, StatedFit.Unusable, difference);
        }

        // the cent goes to the tax, where rounding made it; without any tax to the net
        var largest = computed.TaxLines.Select((l, i) => (Line: l, Index: i)).OrderByDescending(x => x.Line.Tax != 0m).ThenByDescending(x => Math.Abs(x.Line.Gross)).First();
        var moved = computed.TaxLines.ToList();
        moved[largest.Index] = largest.Line.Tax != 0m
            ? With(largest.Line, largest.Line.Net, largest.Line.Tax + difference)
            : With(largest.Line, largest.Line.Net + difference, 0m);
        return new StatedResult(Of(own, moved), StatedFit.Rounded, difference);
    }

    /// <summary>
    /// Whether <paramref name="amount"/>, the partner's amount of a line, is quantity times price: within <see cref="Tolerance"/>, or as far off as cutting the
    /// price to four places can bring it (3,456.789 kWh at 0.31234).
    /// </summary>
    public static bool LineFits(decimal amount, decimal quantity, decimal unitPrice, decimal discountPercent) =>
        Math.Abs(amount - DocumentMath.LineAmount(quantity, unitPrice, discountPercent)) <= Math.Max(Tolerance, (Math.Abs(quantity) * 0.00005m) + 0.01m);

    /// <summary>
    /// What the last counter document of a document with stated amounts takes back: per tax case and rate what the document has, less what the counter documents
    /// before it took, with the other sign. Together they take back the document to the cent.
    /// </summary>
    /// <param name="original">The tax lines of the document.</param>
    /// <param name="before">The tax lines of the counter documents issued before (negative ones for a positive document).</param>
    public static IReadOnlyList<TaxLine> Rest(IReadOnlyList<TaxLine> original, IEnumerable<TaxLine> before)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(before);
        var taken = before.GroupBy(t => (t.CaseKey, t.Percent)).ToDictionary(g => g.Key, g => (Net: g.Sum(t => t.Net), Tax: g.Sum(t => t.Tax)));
        return
        [
            .. original
                .Select(l => taken.TryGetValue((l.CaseKey, l.Percent), out var t) ? With(l, -l.Net - t.Net, -l.Tax - t.Tax) : With(l, -l.Net, -l.Tax))
                .Where(l => l.Net != 0m || l.Tax != 0m),
        ];
    }

    /// <summary>The totals <paramref name="totals"/> with other tax lines: net, tax and gross are their sums.</summary>
    public static DocumentTotals Of(DocumentTotals totals, IReadOnlyList<TaxLine> taxLines)
    {
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentNullException.ThrowIfNull(taxLines);
        return totals with { TaxLines = taxLines, Net = taxLines.Sum(t => t.Net), Tax = taxLines.Sum(t => t.Tax), Gross = taxLines.Sum(t => t.Gross) };
    }

    /// <summary>A tax line with other amounts; a tax the buyer owes itself follows the net.</summary>
    private static TaxLine With(TaxLine line, decimal net, decimal tax)
    {
        var selfAssessed = line.SelfAssessedTax != 0m || (line.Category is TaxCategory.AE or TaxCategory.K && line.Percent != 0m && line.Tax == 0m);
        return line with { Net = net, Tax = tax, Gross = net + tax, SelfAssessedTax = selfAssessed ? TaxMath.Tax(net, line.Percent) : 0m };
    }
}
