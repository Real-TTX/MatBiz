namespace MatBiz.Domain.Documents;

/// <summary>The margin of a document: what is left of the net total after the cost of its items.</summary>
/// <param name="Amount">Net less cost, in cents.</param>
/// <param name="Percent">The amount as a share of the net total, with one place (0 for a net total of 0).</param>
public sealed record Margin(decimal Amount, decimal Percent);

/// <summary>
/// The rule of the margin (V-05): the net total of a document less the cost of its items (quantity times purchase price), as an amount and as
/// percent of the net total with one place. The editor shows it beside a document; the desktop client works it out with the same rule.
/// </summary>
public static class MarginMath
{
    /// <summary>The margin of <paramref name="net"/> with the cost <paramref name="cost"/>: 5445.38 and 3741.38 give 1704.00 and 31.3 %.</summary>
    public static Margin Of(decimal net, decimal cost)
    {
        var amount = Rounding.Commercial(net - cost, 2);
        var percent = net == 0m ? 0m : Rounding.Commercial(amount * 100m / net, 1);
        return new Margin(amount, percent);
    }
}
