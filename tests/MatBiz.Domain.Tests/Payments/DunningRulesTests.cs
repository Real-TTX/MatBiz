using MatBiz.Domain.Payments;

namespace MatBiz.Domain.Tests.Payments;

public sealed class DunningRulesTests
{
    private static readonly DateOnly Due = new(2026, 5, 1);

    private static readonly DunningStep[] Steps = [new(1, 7), new(2, 14), new(3, 14)];

    [Theory]
    [InlineData(0, null)]
    [InlineData(6, null)]
    [InlineData(7, 1)]
    [InlineData(200, 1)]
    public void The_first_letter_waits_its_days_after_the_due_date(int days, int? level) => Assert.Equal(level, DunningRules.Next(Due.AddDays(days), Due, 0, null, null, Steps)?.Level);

    [Fact]
    public void Every_other_letter_waits_its_days_after_the_one_before()
    {
        var first = Due.AddDays(10);
        Assert.Null(DunningRules.Next(first.AddDays(13), Due, 1, first, null, Steps));
        Assert.Equal(2, DunningRules.Next(first.AddDays(14), Due, 1, first, null, Steps)?.Level);
        Assert.Equal(3, DunningRules.Next(first.AddDays(28), Due, 2, first.AddDays(14), null, Steps)?.Level);

        // no level is left, whatever time passes; without a day of the letter before the due date counts
        Assert.Null(DunningRules.Next(first.AddDays(900), Due, 3, first, null, Steps));
        Assert.Equal(2, DunningRules.Next(Due.AddDays(14), Due, 1, null, null, Steps)?.Level);
    }

    [Fact]
    public void The_next_letter_comes_after_the_day_to_pay_of_the_one_before()
    {
        var letter = Due.AddDays(10);

        // what the letter says counts, not what the levels say now; a day to pay that is over earlier changes nothing
        foreach (var steps in new[] { Steps, [.. Steps.Select(s => s with { PaymentDays = 60 })] })
        {
            Assert.Null(DunningRules.Next(letter.AddDays(14), Due, 1, letter, letter.AddDays(14), steps));
            Assert.Equal(2, DunningRules.Next(letter.AddDays(15), Due, 1, letter, letter.AddDays(14), steps)?.Level);
            Assert.Null(DunningRules.Next(letter.AddDays(30), Due, 2, letter, letter.AddDays(30), steps));
            Assert.Equal(3, DunningRules.Next(letter.AddDays(31), Due, 2, letter, letter.AddDays(30), steps)?.Level);
            Assert.Null(DunningRules.Next(letter.AddDays(13), Due, 1, letter, letter.AddDays(7), steps));
            Assert.Equal(2, DunningRules.Next(letter.AddDays(14), Due, 1, letter, letter.AddDays(7), steps)?.Level);
        }
    }

    [Fact]
    public void Nothing_is_due_without_a_due_date_or_before_it()
    {
        Assert.Null(DunningRules.Next(Due.AddDays(400), null, 0, null, null, Steps));
        Assert.Null(DunningRules.Next(Due, Due, 0, null, null, [new DunningStep(1, 0)]));
        Assert.Equal(1, DunningRules.Next(Due.AddDays(1), Due, 0, null, null, [new DunningStep(1, 0)])?.Level);
        Assert.Null(DunningRules.Next(Due.AddDays(400), Due, 0, null, null, []));
    }

    [Fact]
    public void The_levels_may_come_in_any_order_and_leave_out_a_number() =>
        Assert.Equal(4, DunningRules.Next(Due.AddDays(100), Due, 1, Due.AddDays(7), null, [new DunningStep(5, 1), new DunningStep(4, 1), new DunningStep(1, 1)])?.Level);

    [Fact]
    public void The_credit_goes_to_the_oldest_item_first()
    {
        Assert.Equal([0m, 30m, 20m], DunningRules.Deduct([100m, 50m, 20m], 120m));
        Assert.Equal([0m, 0m], DunningRules.Deduct([100m, 50m], 500m));
        Assert.Equal([100m, 50m], DunningRules.Deduct([100m, 50m], 0m));
        Assert.Equal([100m], DunningRules.Deduct([100m], -10m));
        Assert.Empty(DunningRules.Deduct([], 10m));
    }

    [Theory]
    [InlineData("10", "0", true)]
    [InlineData("0", "0", false)]
    [InlineData("9.99", "10", false)]
    [InlineData("10", "10", true)]
    public void Only_what_reaches_the_minimum_is_worth_a_letter(string amount, string minimum, bool worth) => Assert.Equal(worth, DunningRules.IsWorth(Dec(amount), Dec(minimum)));

    [Theory]
    [InlineData("1000", "9", 30, "7.40")]
    [InlineData("1000", "9", 365, "90.00")]
    [InlineData("1000", "0", 30, "0")]
    [InlineData("1000", "9", 0, "0")]
    [InlineData("-5", "9", 30, "0")]
    [InlineData("0.01", "9", 30, "0")]
    public void Interest_is_for_the_days_of_a_year(string open, string percent, int days, string expected) =>
        Assert.Equal(Dec(expected), DunningRules.Interest(Dec(open), Dec(percent), days));

    private static decimal Dec(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
