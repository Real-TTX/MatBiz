namespace MatBiz.Domain.Pricing;

/// <summary>A line of an order as the credit limit sees it.</summary>
/// <param name="Amount">What the line costs, after its own discount, in the price mode of the order.</param>
/// <param name="TaxPercent">The tax of the line.</param>
/// <param name="Quantity">Its quantity; negative for a deduction.</param>
/// <param name="Unbilled">How much of it no invoice has yet.</param>
public sealed record CreditLine(decimal Amount, decimal TaxPercent, decimal Quantity, decimal Unbilled);

/// <summary>What stands against the credit limit of a customer (E-15).</summary>
public static class CreditRules
{
    /// <summary>
    /// What of an order over <paramref name="gross"/> is not billed yet: all of it while nothing is billed, else the share of its lines. The discount of the document is
    /// spread over the lines, so what is billed and what is not add up to the order.
    /// </summary>
    public static decimal Unbilled(decimal gross, PriceMode mode, IReadOnlyCollection<CreditLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.All(l => l.Unbilled == l.Quantity))
        {
            return gross;
        }

        var (all, open) = (0m, 0m);
        foreach (var line in lines.Where(l => l.Quantity != 0m))
        {
            var amount = mode == PriceMode.Net ? line.Amount * (100m + line.TaxPercent) / 100m : line.Amount;
            all += amount;
            open += amount * Share(line);
        }

        // lines that cancel each other out have no share: nothing is known of the parts, so the whole order counts while something of it is open
        return all == 0m ? (lines.Any(l => Share(l) > 0m) ? gross : 0m) : Rounding.Commercial(gross * open / all, 2);
    }

    /// <summary>Whether <paramref name="used"/> is more than <paramref name="limit"/>; without a limit nothing is.</summary>
    public static bool IsOver(decimal? limit, decimal used) => limit is { } max && used > max;

    /// <summary>The part of a line that is open, from 0 to 1: more delivered or billed than ordered leaves nothing, never less than nothing.</summary>
    private static decimal Share(CreditLine line) => line.Quantity == 0m ? 0m : Math.Clamp(line.Unbilled / line.Quantity, 0m, 1m);
}
