using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Tax;

public sealed class TaxMathTests
{
    private static readonly TaxProfile De = TaxProfiles.Germany;
    private static readonly DateOnly Day = new(2026, 12, 13);

    private static TaxDecision Decision(string caseKey, string? rateClass)
    {
        var result = TaxEngine.Decide(De, caseKey, rateClass, Day);
        Assert.True(result.IsOk, result.Problem?.Code);
        return result.Value!;
    }

    private static TaxDecision ByPercent(decimal percent) => percent switch
    {
        19m => Decision(TaxCaseKeys.Taxable, TaxRateClasses.Standard),
        7m => Decision(TaxCaseKeys.Taxable, TaxRateClasses.Reduced),
        0m => Decision(TaxCaseKeys.Taxable, TaxRateClasses.Zero),
        _ => throw new ArgumentOutOfRangeException(nameof(percent)),
    };

    [Theory]
    [InlineData("1500.00", "19", "1500.00", "285.00")]
    [InlineData("0.33;0.33;0.33", "19", "0.99", "0.19")]
    [InlineData("7.50", "19", "7.50", "1.43")]
    [InlineData("3.50", "7", "3.50", "0.25")]
    [InlineData("-7.50", "19", "-7.50", "-1.43")]
    public void Tax_is_rounded_once_on_the_sum_of_a_group(string amounts, string percent, string net, string tax)
    {
        var decision = ByPercent(Inv.Dec(percent));
        var lines = TaxMath.Breakdown(Inv.Decs(amounts).Select(a => (decision, a)), PriceMode.Net, De);

        var line = Assert.Single(lines);
        Assert.Equal(Inv.Dec(net), line.Net);
        Assert.Equal(Inv.Dec(tax), line.Tax);
        Assert.Equal(Inv.Dec(net) + Inv.Dec(tax), line.Gross);
        Assert.Equal(0m, line.SelfAssessedTax);
    }

    [Fact]
    public void Rounding_per_position_would_lose_a_cent()
    {
        Assert.Equal(0.18m, 3 * TaxMath.Tax(0.33m, 19m));
        Assert.Equal(0.19m, TaxMath.Tax(0.99m, 19m));
    }

    [Theory]
    [InlineData("119.00", "19", "119.00", "100.00", "19.00")]
    [InlineData("100.00", "19", "100.00", "84.03", "15.97")]
    [InlineData("9.99", "7", "9.99", "9.34", "0.65")]
    [InlineData("0.99;0.99;0.99", "19", "2.97", "2.50", "0.47")]
    [InlineData("-100.00", "19", "-100.00", "-84.03", "-15.97")]
    public void Gross_prices_are_split_once_per_group(string amounts, string percent, string gross, string net, string tax)
    {
        var decision = ByPercent(Inv.Dec(percent));
        var lines = TaxMath.Breakdown(Inv.Decs(amounts).Select(a => (decision, a)), PriceMode.Gross, De);

        var line = Assert.Single(lines);
        Assert.Equal(Inv.Dec(gross), line.Gross);
        Assert.Equal(Inv.Dec(net), line.Net);
        Assert.Equal(Inv.Dec(tax), line.Tax);
    }

    [Fact]
    public void The_groups_of_generation_2_still_add_up()
    {
        // SalesRulesTests.The_vat_is_computed_once_per_rate_and_added_up of generation 2: 3 × 10.01 and 2 × 0.05 at 19 %, 4.99 at 7 %, 100 at 0 %.
        (TaxDecision, decimal)[] amounts =
        [
            (ByPercent(19m), 30.03m),
            (ByPercent(7m), 4.99m),
            (ByPercent(19m), 0.10m),
            (ByPercent(0m), 100.00m),
        ];

        var lines = TaxMath.Breakdown(amounts, PriceMode.Net, De);

        Assert.Equal([19m, 7m, 0m], lines.Select(l => l.Percent));
        Assert.Equal((30.13m, 5.72m), (lines[0].Net, lines[0].Tax));
        Assert.Equal((4.99m, 0.35m), (lines[1].Net, lines[1].Tax));
        Assert.Equal((100.00m, 0.00m), (lines[2].Net, lines[2].Tax));
        Assert.Equal([TaxCategory.S, TaxCategory.S, TaxCategory.Z], lines.Select(l => l.Category));
        Assert.Equal(135.12m, lines.Sum(l => l.Net));
        Assert.Equal(6.07m, lines.Sum(l => l.Tax));
        Assert.Equal(141.19m, lines.Sum(l => l.Gross));
    }

    [Fact]
    public void A_margin_line_shows_no_tax()
    {
        (TaxDecision, decimal)[] amounts =
        [
            (Decision(TaxCaseKeys.Margin, TaxRateClasses.Standard), 449.00m),
            (Decision(TaxCaseKeys.Taxable, TaxRateClasses.Standard), 10.00m),
        ];

        var lines = TaxMath.Breakdown(amounts, PriceMode.Net, De);

        Assert.Equal([TaxCaseKeys.Taxable, TaxCaseKeys.Margin], lines.Select(l => l.CaseKey));
        var margin = lines[1];
        Assert.Equal((0m, 449.00m, 0m, 449.00m, TaxCategory.E), (margin.Percent, margin.Net, margin.Tax, margin.Gross, margin.Category));
        Assert.Equal(460.90m, lines.Sum(l => l.Gross));
        Assert.Equal(1.90m, lines.Sum(l => l.Tax));
    }

    [Theory]
    [InlineData(PriceMode.Net)]
    [InlineData(PriceMode.Gross)]
    public void A_self_assessed_case_shows_no_tax_but_carries_it(PriceMode mode)
    {
        var decision = Decision(TaxCaseKeys.InputReverseCharge, TaxRateClasses.Standard);
        Assert.True(decision.SelfAssessed);
        Assert.Equal(19m, decision.Percent);

        var line = Assert.Single(TaxMath.Breakdown([(decision, 1000.00m)], mode, De));

        Assert.Equal(0m, line.Tax);
        Assert.Equal(190.00m, line.SelfAssessedTax);
        Assert.Equal(1000.00m, line.Net);
        Assert.Equal(1000.00m, line.Gross);
        Assert.Equal(TaxCategory.AE, line.Category);
    }

    [Fact]
    public void Lines_with_the_same_rate_follow_the_order_of_the_cases()
    {
        (TaxDecision, decimal)[] amounts =
        [
            (Decision(TaxCaseKeys.Export, null), 50m),
            (Decision(TaxCaseKeys.Margin, TaxRateClasses.Standard), 20m),
            (Decision(TaxCaseKeys.Taxable, TaxRateClasses.Zero), 10m),
            (Decision(TaxCaseKeys.Taxable, TaxRateClasses.Reduced), 5m),
        ];

        var lines = TaxMath.Breakdown(amounts, PriceMode.Net, De);

        Assert.Equal(["taxable/7", "taxable/0", "export/0", "margin/0"], lines.Select(l => $"{l.CaseKey}/{l.Percent:0}"));
    }

    [Fact]
    public void Nothing_gives_no_lines()
    {
        Assert.Empty(TaxMath.Breakdown([], PriceMode.Net));
    }

    [Theory]
    [InlineData("0.125", "0.13")]
    [InlineData("-0.125", "-0.13")]
    [InlineData("0.124", "0.12")]
    public void Round_goes_away_from_zero_at_the_half(string value, string expected)
    {
        Assert.Equal(Inv.Dec(expected), TaxMath.Round(Inv.Dec(value)));
        Assert.Equal(MatBill.Domain.Billing.InvoiceMath.Round(Inv.Dec(value)), TaxMath.Round(Inv.Dec(value)));
    }
}
