using MatBiz.Domain.Pricing;

namespace MatBiz.Domain.Tests.Pricing;

/// <summary>What of an order still stands against the credit limit (E-15).</summary>
public sealed class CreditRulesTests
{
    [Fact]
    public void An_order_nothing_is_billed_of_counts_as_it_is()
    {
        Assert.Equal(118.99m, CreditRules.Unbilled(118.99m, PriceMode.Net, [new CreditLine(100m, 19m, 3m, 3m)]));
        Assert.Equal(118.99m, CreditRules.Unbilled(118.99m, PriceMode.Net, []));
    }

    [Theory]
    [InlineData(1, "79.33")]
    [InlineData(2, "39.67")]
    [InlineData(3, "0.00")]
    [InlineData(4, "0.00")]
    public void A_part_that_is_billed_counts_no_more(int billed, string expected) => Assert.Equal(
        decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
        CreditRules.Unbilled(119m, PriceMode.Net, [new CreditLine(100m, 19m, 3m, 3m - billed)]));

    [Fact]
    public void Tax_and_discount_of_the_document_are_spread_over_its_lines()
    {
        // 100 at 19 % and 100 at 7 %, net: 226 gross; 10 % off the document: 203.40
        CreditLine[] net = [new(100m, 19m, 1m, 0m), new(100m, 7m, 1m, 1m)];
        Assert.Equal(96.30m, CreditRules.Unbilled(203.40m, PriceMode.Net, net));

        // the same shares of gross prices need no tax
        CreditLine[] gross = [new(119m, 19m, 1m, 0m), new(107m, 7m, 1m, 1m)];
        Assert.Equal(96.30m, CreditRules.Unbilled(203.40m, PriceMode.Gross, gross));
    }

    [Fact]
    public void A_deduction_is_billed_with_its_own_sign_and_lines_that_cancel_out_keep_the_order()
    {
        CreditLine[] deduction = [new(100m, 0m, 1m, 0m), new(-20m, 0m, -1m, -1m)];
        Assert.Equal(-20m, CreditRules.Unbilled(80m, PriceMode.Net, deduction));
        CreditLine[] nothing = [new(100m, 0m, 1m, 0m), new(-100m, 0m, -1m, -1m)];
        Assert.Equal(12m, CreditRules.Unbilled(12m, PriceMode.Net, nothing));
        Assert.Equal(0m, CreditRules.Unbilled(12m, PriceMode.Net, [new(100m, 0m, 1m, 0m), new(-100m, 0m, -1m, 0m)]));
    }

    [Theory]
    [InlineData(null, 1000000, false)]
    [InlineData(1000, 1000, false)]
    [InlineData(1000, 1000.01, true)]
    [InlineData(0, 0.01, true)]
    [InlineData(0, 0, false)]
    public void Over_the_limit_is_more_than_the_limit(int? limit, double used, bool over) => Assert.Equal(over, CreditRules.IsOver(limit, (decimal)used));
}
