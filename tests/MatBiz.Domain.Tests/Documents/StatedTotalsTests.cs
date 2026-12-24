using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Documents;

/// <summary>The amounts of a paper somebody else wrote against what its lines give (W-04).</summary>
public sealed class StatedTotalsTests
{
    private static readonly TaxProfile De = TaxProfiles.Germany;
    private static readonly DateOnly Day = new(2026, 12, 11);

    private static TaxDecision Decision(string caseKey, string rateClass = TaxRateClasses.Standard)
    {
        var result = TaxEngine.Decide(De, caseKey, rateClass, Day);
        Assert.True(result.IsOk, result.Problem?.Code);
        return result.Value!;
    }

    private static readonly TaxDecision Standard = Decision(TaxCaseKeys.Input);
    private static readonly TaxDecision Reduced = Decision(TaxCaseKeys.Input, TaxRateClasses.Reduced);

    private static DocumentTotals Totals(params (TaxDecision Decision, decimal Amount)[] lines) =>
        DocumentMath.Totals(lines.Select(l => new DocumentAmount(l.Decision, l.Amount)), PriceMode.Net, profile: De);

    [Fact]
    public void Nothing_stated_leaves_what_the_lines_give()
    {
        var computed = Totals((Standard, 100m));
        var result = StatedTotals.Apply(computed, new StatedTotals([]));
        Assert.Equal((StatedFit.Exact, 119m, 0m), (result.Fit, result.Totals.Payable, result.Difference));
    }

    [Fact]
    public void The_tax_of_the_partner_counts_when_it_rounded_per_line()
    {
        // three lines of 0.33: 0.99 net, 0.19 tax for the sum, but 3 × 0.06 = 0.18 for the lines
        var result = StatedTotals.Apply(Totals((Standard, 0.99m)), new StatedTotals([new StatedTax(TaxCaseKeys.Input, 19m, 0.99m, 0.18m)]));
        Assert.Equal(StatedFit.Rounded, result.Fit);
        Assert.Equal((0.99m, 0.18m, 1.17m), (result.Totals.Net, result.Totals.Tax, result.Totals.Gross));
        Assert.Equal(-0.01m, result.Difference);
    }

    [Theory]
    [InlineData(19.02, StatedFit.Rounded)]
    [InlineData(19.03, StatedFit.Differs)]
    public void Two_cents_are_rounding_and_three_are_not(double tax, StatedFit fit)
    {
        var result = StatedTotals.Apply(Totals((Standard, 100m)), new StatedTotals([new StatedTax(TaxCaseKeys.Input, 19m, 100m, (decimal)tax)]));
        Assert.Equal(fit, result.Fit);
        Assert.Equal(100m + (decimal)tax, result.Totals.Gross);
    }

    [Fact]
    public void Several_rates_each_keep_their_own_amounts()
    {
        var stated = new StatedTotals([new StatedTax(TaxCaseKeys.Input, 7m, 50.01m, 3.50m), new StatedTax(TaxCaseKeys.Input, 19m, 100m, 19m)]);
        var result = StatedTotals.Apply(Totals((Standard, 100m), (Reduced, 50m)), stated);
        Assert.Equal(StatedFit.Rounded, result.Fit);
        Assert.Equal(172.51m, result.Totals.Gross);
        Assert.Equal(50.01m, result.Totals.TaxLines.Single(t => t.Percent == 7m).Net);
    }

    [Fact]
    public void Amounts_that_cancel_out_still_differ()
    {
        // ten more at 7 % and ten less at 19 %: the net is right, the tax is not where the lines say
        var stated = new StatedTotals([new StatedTax(TaxCaseKeys.Input, 7m, 60m, 4.20m), new StatedTax(TaxCaseKeys.Input, 19m, 90m, 17.10m)]);
        Assert.Equal(StatedFit.Differs, StatedTotals.Apply(Totals((Standard, 100m), (Reduced, 50m)), stated).Fit);
    }

    [Fact]
    public void Another_rate_than_the_lines_have_is_unusable_unless_the_total_is_right()
    {
        var other = StatedTotals.Apply(Totals((Standard, 100m)), new StatedTotals([new StatedTax(TaxCaseKeys.Input, 7m, 100m, 7m)]));
        Assert.Equal((StatedFit.Unusable, 119m, -12m), (other.Fit, other.Totals.Gross, other.Difference));

        var same = StatedTotals.Apply(Totals((Standard, 100m)), new StatedTotals([new StatedTax(TaxCaseKeys.InputNone, 0m, 119m, 0m)]));
        Assert.Equal((StatedFit.Exact, 19m), (same.Fit, same.Totals.Tax));
    }

    [Fact]
    public void A_typed_total_moves_the_tax_by_the_cent_of_the_rounding()
    {
        var result = StatedTotals.Apply(Totals((Standard, 100m), (Reduced, 50m)), new StatedTotals([], 172.49m));
        Assert.Equal((StatedFit.Rounded, 150m, 22.49m, 172.49m), (result.Fit, result.Totals.Net, result.Totals.Tax, result.Totals.Gross));
        Assert.Equal(18.99m, result.Totals.TaxLines.Single(t => t.Percent == 19m).Tax);
    }

    [Fact]
    public void Without_tax_the_cent_goes_to_the_net()
    {
        var result = StatedTotals.Apply(Totals((Decision(TaxCaseKeys.InputNone), 100m)), new StatedTotals([], 100.01m));
        Assert.Equal((StatedFit.Rounded, 100.01m, 0m), (result.Fit, result.Totals.Net, result.Totals.Tax));
    }

    [Fact]
    public void A_typed_total_that_is_wrong_changes_nothing()
    {
        var result = StatedTotals.Apply(Totals((Standard, 100m)), new StatedTotals([], 129m));
        Assert.Equal((StatedFit.Unusable, 119m, 10m), (result.Fit, result.Totals.Gross, result.Difference));
        Assert.Equal(StatedFit.Unusable, StatedTotals.Apply(DocumentTotals.Empty, new StatedTotals([], 0.01m)).Fit);
    }

    [Fact]
    public void A_tax_the_buyer_owes_follows_the_stated_net()
    {
        var reverse = Decision(TaxCaseKeys.InputReverseCharge);
        var result = StatedTotals.Apply(Totals((reverse, 1000m)), new StatedTotals([new StatedTax(TaxCaseKeys.InputReverseCharge, reverse.Percent, 1000.02m, 0m)]));
        var line = Assert.Single(result.Totals.TaxLines);
        Assert.Equal((1000.02m, 0m, 1000.02m, 190m), (line.Net, line.Tax, line.Gross, line.SelfAssessedTax));
    }

    [Fact]
    public void Rounding_and_what_was_paid_before_change_only_what_is_to_be_paid()
    {
        var totals = StatedTotals.Apply(Totals((Standard, 100m)), new StatedTotals([], null, 0.05m, 19.05m)).Totals;
        Assert.Equal((119m, 100m), (totals.Gross, totals.Payable));
    }

    [Theory]
    [InlineData(1079.69, 3456.789, 0.3123, 0, true)]
    [InlineData(1080.69, 3456.789, 0.3123, 0, false)]
    [InlineData(10.02, 1, 10, 0, true)]
    [InlineData(10.03, 1, 10, 0, false)]
    [InlineData(9, 1, 10, 10, true)]
    public void A_line_may_be_off_by_what_cutting_its_price_costs(double amount, double quantity, double price, double discount, bool fits) =>
        Assert.Equal(fits, StatedTotals.LineFits((decimal)amount, (decimal)quantity, (decimal)price, (decimal)discount));

    [Fact]
    public void The_last_counter_document_takes_what_is_left_to_the_cent()
    {
        var original = StatedTotals.Apply(
            Totals((Standard, 100m), (Reduced, 50m)),
            new StatedTotals([new StatedTax(TaxCaseKeys.Input, 7m, 50.01m, 3.50m), new StatedTax(TaxCaseKeys.Input, 19m, 100m, 19.01m)])).Totals;

        var all = StatedTotals.Rest(original.TaxLines, []);
        Assert.Equal(-original.Gross, all.Sum(t => t.Gross));

        // the first one took the goods at 7 % and half of the others
        var first = Totals((Standard, -50m), (Reduced, -50m)).TaxLines;
        var rest = StatedTotals.Rest(original.TaxLines, first);
        Assert.Equal((-0.01m, 0m), rest.Where(t => t.Percent == 7m).Select(t => (t.Net, t.Tax)).Single());
        Assert.Equal((-50m, -9.51m), rest.Where(t => t.Percent == 19m).Select(t => (t.Net, t.Tax)).Single());
        Assert.Equal(-original.Gross, first.Concat(rest).Sum(t => t.Gross));
        Assert.Empty(StatedTotals.Rest(original.TaxLines, [.. first, .. rest]));
    }
}
