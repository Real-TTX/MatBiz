using MatBiz.Domain.Pos;

namespace MatBiz.Domain.Tests.Pos;

/// <summary>The money of a till: change, parts, coins, the cash that has to be there.</summary>
public sealed class PosMathTests
{
    private static TenderPart Cash(decimal given) => new(TenderKind.Cash, given);

    private static TenderPart Card(decimal given) => new(TenderKind.Card, given);

    [Fact]
    public void Cash_gives_change_and_only_what_stays_counts()
    {
        var paid = PosMath.Settle(11.90m, [Cash(20m)]);
        Assert.Equal((TenderProblem.None, 20m, 8.10m), (paid.Problem, paid.Tendered, paid.Change));
        Assert.Equal([11.90m], paid.Applied);
    }

    [Fact]
    public void Too_little_is_refused_and_says_what_is_missing()
    {
        var paid = PosMath.Settle(11.90m, [Cash(10m)]);
        Assert.Equal((TenderProblem.TooLittle, 1.90m, 0m), (paid.Problem, paid.Missing, paid.Change));
        Assert.Empty(paid.Applied);
        Assert.Equal((TenderProblem.TooLittle, 5m), (PosMath.Settle(5m, []).Problem, PosMath.Settle(5m, []).Missing));
    }

    [Fact]
    public void Parts_have_to_match_and_the_change_comes_off_the_cash()
    {
        var paid = PosMath.Settle(100m, [Card(70m), Cash(50m)]);
        Assert.Equal((TenderProblem.None, 20m), (paid.Problem, paid.Change));
        Assert.Equal([70m, 30m], paid.Applied);

        // two parts of cash: the change comes off the last ones
        Assert.Equal([10m, 0m], PosMath.Settle(10m, [Cash(10m), Cash(5m)]).Applied);
        Assert.Equal(100m, paid.Applied.Sum());

        // a card never gives cash back, and cash on top of what is paid is a slip
        Assert.Equal(TenderProblem.TooMuch, PosMath.Settle(100m, [Card(120m)]).Problem);
        Assert.Equal(TenderProblem.TooMuch, PosMath.Settle(100m, [Card(100m), Cash(5m)]).Problem);
        Assert.Equal((TenderProblem.TooLittle, 30m), (PosMath.Settle(100m, [Card(70m)]).Problem, PosMath.Settle(100m, [Card(70m)]).Missing));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1.005)]
    public void An_amount_that_is_none_is_refused(double given) => Assert.Equal(TenderProblem.Amount, PosMath.Settle(1m, [Cash((decimal)given)]).Problem);

    [Fact]
    public void Cash_comes_in_steps_of_the_smallest_coin()
    {
        Assert.Equal(TenderProblem.None, PosMath.Settle(9.95m, [Cash(10m)], 0.05m).Problem);
        Assert.Equal(TenderProblem.Coins, PosMath.Settle(9.95m, [Cash(9.98m)], 0.05m).Problem);
        Assert.Equal(TenderProblem.Coins, PosMath.Settle(9.95m, [Card(5.02m), Cash(5m)], 0.05m).Problem);
        Assert.Equal(TenderProblem.None, PosMath.Settle(9.98m, [Card(9.98m)], 0.05m).Problem);
    }

    [Fact]
    public void Nothing_to_pay_needs_no_money()
    {
        Assert.Equal(TenderProblem.None, PosMath.Settle(0m, []).Problem);
        Assert.Equal(TenderProblem.TooMuch, PosMath.Settle(0m, [Cash(5m)]).Problem);
    }

    [Fact]
    public void The_expected_cash_and_the_difference()
    {
        Assert.Equal(215.50m, PosMath.ExpectedCash(150m, 85.50m, 30m, 50m));
        Assert.Equal(-0.50m, PosMath.Difference(215m, 215.50m));
    }

    [Fact]
    public void Suggestions_begin_with_the_exact_amount_and_go_up()
    {
        Assert.Equal([11.90m, 15m, 20m, 50m], PosMath.Suggest(11.90m));
        Assert.Equal([20m, 50m, 100m, 200m], PosMath.Suggest(20m));
        Assert.Empty(PosMath.Suggest(0m));
    }
}
