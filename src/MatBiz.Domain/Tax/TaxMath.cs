namespace MatBiz.Domain.Tax;

/// <summary>
/// The arithmetic of tax: two places, a half away from zero (as <c>InvoiceMath.Round</c> of MatBill.Domain), and the tax worked out
/// <b>once</b> per group of case and rate on the sum of its amounts, never per position, so the numbers on the document always add up.
/// </summary>
public static class TaxMath
{
    /// <summary><paramref name="value"/> to two places, a half away from zero.</summary>
    public static decimal Round(decimal value) => Rounding.Commercial(value, 2);

    /// <summary>
    /// <paramref name="amount"/> rounded to a multiple of <paramref name="step"/> (the smallest cash amount of a currency, 0.05 for CHF), a
    /// half away from zero; a step of 0.01 or less is <see cref="Round"/>. 12.32 → 12.30, 12.33 → 12.35, 12.375 → 12.40, −12.33 → −12.35.
    /// </summary>
    public static decimal CashRound(decimal amount, decimal step)
        => step <= 0.01m ? Round(amount) : Round(Math.Round(amount / step, MidpointRounding.AwayFromZero) * step);

    /// <summary>The tax on a net amount: <c>Round(net × percent / 100)</c>.</summary>
    public static decimal Tax(decimal net, decimal percent) => Round(net * percent / 100m);

    /// <summary>The net amount contained in a gross amount: <c>Round(gross × 100 / (100 + percent))</c>.</summary>
    public static decimal NetOfGross(decimal gross, decimal percent) => Round(gross * 100m / (100m + percent));

    /// <summary>
    /// The tax lines of a document from its positions (each a decision and an amount, already reduced by discounts), grouped by case and
    /// rate. With <see cref="PriceMode.Net"/> the amounts are net: Net = sum, Tax = <see cref="Tax"/>(Net), Gross = Net + Tax. With
    /// <see cref="PriceMode.Gross"/> they are gross: Gross = sum, Net = <see cref="NetOfGross"/>(Gross), Tax = Gross − Net.
    /// A self-assessed case (reverse charge, intra-community acquisition) shows no tax: its amounts are taken as they are (Net = Gross =
    /// sum, Tax = 0, in both modes, as such a document never contains tax), and <see cref="TaxLine.SelfAssessedTax"/> is
    /// <see cref="Tax"/>(Net). Order: rate descending, then <see cref="TaxCase.Sort"/> of the case in <paramref name="profile"/> (without
    /// a profile: the case key).
    /// </summary>
    public static IReadOnlyList<TaxLine> Breakdown(IEnumerable<(TaxDecision Decision, decimal Amount)> amounts, PriceMode priceMode, TaxProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        return [.. amounts
            .GroupBy(a => (a.Decision.CaseKey, a.Decision.Percent))
            .Select(g => Line(g.First().Decision, g.Sum(a => a.Amount), priceMode))
            .OrderByDescending(l => l.Percent)
            .ThenBy(l => profile?.Case(l.CaseKey)?.Sort ?? int.MaxValue)
            .ThenBy(l => l.CaseKey, StringComparer.Ordinal)];
    }

    private static TaxLine Line(TaxDecision decision, decimal sum, PriceMode priceMode)
    {
        var percent = decision.Percent;
        if (decision.SelfAssessed)
        {
            return new TaxLine(decision.CaseKey, percent, decision.Category, sum, 0m, sum, Tax(sum, percent));
        }

        if (priceMode == PriceMode.Gross)
        {
            var net = NetOfGross(sum, percent);
            return new TaxLine(decision.CaseKey, percent, decision.Category, net, sum - net, sum, 0m);
        }

        var tax = Tax(sum, percent);
        return new TaxLine(decision.CaseKey, percent, decision.Category, sum, tax, sum + tax, 0m);
    }
}
