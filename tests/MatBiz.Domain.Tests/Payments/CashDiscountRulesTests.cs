using MatBiz.Domain.Payments;

namespace MatBiz.Domain.Tests.Payments;

public sealed class CashDiscountRulesTests
{
    private static readonly DateOnly Until = new(2026, 6, 10);

    [Theory]
    [InlineData(-3, 0, true)]
    [InlineData(0, 0, true)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, true)]
    [InlineData(4, 3, false)]
    [InlineData(1, -5, false)]
    public void The_last_day_and_the_days_of_grace_count(int daysAfter, int grace, bool within) =>
        Assert.Equal(within, CashDiscountRules.IsWithin(Until.AddDays(daysAfter), Until, grace));

    [Fact]
    public void Without_a_period_there_is_no_discount() => Assert.False(CashDiscountRules.IsWithin(Until, null, 30));

    [Theory]
    [InlineData("497.40", "2", "9.95")]
    [InlineData("297.40", "3", "8.92")]
    [InlineData("0.01", "50", "0.01")]
    [InlineData("0", "2", "0")]
    [InlineData("-20", "2", "0")]
    [InlineData("100", "0", "0")]
    public void It_is_a_share_of_what_is_open(string open, string percent, string expected) =>
        Assert.Equal(Dec(expected), CashDiscountRules.On(Dec(open), Dec(percent)));

    [Theory]
    [InlineData("108.10", "3", "0.05", "3.25")] // 104.86 is asked for with 104.85
    [InlineData("107.00", "3", "0.05", "3.20")] // 103.79 with 103.80
    [InlineData("100.00", "2", "0.05", "2.00")]
    [InlineData("0.34", "3", "0.05", "0")] // 0.33 with 0.35: never more than is open
    [InlineData("0.02", "3", "0.05", "0")]
    [InlineData("0.03", "50", "0.05", "0.03")]
    [InlineData("108.10", "0", "0.05", "0")]
    [InlineData("-20", "3", "0.05", "0")]
    [InlineData("497.40", "2", "0.01", "9.95")]
    public void The_paper_says_it_with_the_rounding_of_its_currency(string open, string percent, string step, string expected) =>
        Assert.Equal(Dec(expected), CashDiscountRules.Printed(Dec(open), Dec(percent), Dec(step)));

    [Fact]
    public void One_rate_splits_into_net_and_tax()
    {
        var part = Assert.Single(CashDiscountRules.Split([new TaxPart("domestic", 19m, 200m, 38m, 238m)], 4.76m));
        Assert.Equal(new TaxPart("domestic", 19m, 4m, 0.76m, 4.76m), part);
    }

    [Theory]
    [InlineData("0.01")]
    [InlineData("3.33")]
    [InlineData("7.77")]
    [InlineData("-7.77")]
    [InlineData("100.00")]
    public void Several_rates_add_up_to_the_cent(string text)
    {
        var discount = Dec(text);
        List<TaxPart> taxes =
        [
            new("domestic", 19m, 100m, 19m, 119m),
            new("domestic", 7m, 33.33m, 2.33m, 35.66m),
            new("exempt", 0m, 12.34m, 0m, 12.34m),
        ];
        var parts = CashDiscountRules.Split(taxes, discount);
        Assert.Equal(discount, parts.Sum(p => p.Gross));
        Assert.All(parts, p => Assert.Equal(p.Gross, p.Net + p.Tax));
        Assert.All(parts.Where(p => p.TaxCase == "exempt"), p => Assert.Equal(0m, p.Tax));
        Assert.Equal(parts.Select(p => (p.TaxCase, p.Percent)), taxes.Select(t => (t.TaxCase, t.Percent)).Where(t => parts.Any(p => (p.TaxCase, p.Percent) == t)));
    }

    [Fact]
    public void Taking_it_back_is_the_same_with_the_other_sign()
    {
        List<TaxPart> taxes = [new("domestic", 19m, 100m, 19m, 119m), new("domestic", 7m, 50m, 3.5m, 53.5m)];
        var there = CashDiscountRules.Split(taxes, 5.17m);
        var back = CashDiscountRules.Split(taxes, -5.17m);
        Assert.Equal(there.Select(t => (-t.Net, -t.Tax, -t.Gross)), back.Select(b => (b.Net, b.Tax, b.Gross)));
    }

    [Fact]
    public void Nothing_splits_into_nothing()
    {
        Assert.Empty(CashDiscountRules.Split([], 5m));
        Assert.Empty(CashDiscountRules.Split([new TaxPart("domestic", 19m, 100m, 19m, 119m)], 0m));

        // an invoice over nothing: the whole amount goes to the one group there is, never lost
        Assert.Equal(5m, CashDiscountRules.Split([new TaxPart("domestic", 19m, 0m, 0m, 0m)], 5m).Sum(p => p.Gross));
    }

    private static decimal Dec(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
