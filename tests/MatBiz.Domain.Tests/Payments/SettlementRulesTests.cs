using System.Globalization;
using MatBiz.Domain.Payments;

namespace MatBiz.Domain.Tests.Payments;

public sealed class SettlementRulesTests
{
    [Theory]
    [InlineData("0.01", true)]
    [InlineData("9999999999.99", true)]
    [InlineData("10000000000", false)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("1.005", false)]
    [InlineData("1.100", true)]
    public void An_amount_is_above_zero_with_two_places(string amount, bool valid) => Assert.Equal(valid, SettlementRules.IsAmount(Dec(amount)));

    [Theory]
    [InlineData("297.40", "300.00", false)]
    [InlineData("297.40", "297.40", true)]
    [InlineData("-50", "50", true)]
    [InlineData("-50", "50.01", false)]
    [InlineData("0", "0.01", false)]
    public void An_item_never_takes_more_than_is_open(string open, string amount, bool fits) => Assert.Equal(fits, SettlementRules.Fits(Dec(open), Dec(amount)));

    [Theory]
    [InlineData("100", "100", SettlementState.Open)]
    [InlineData("100", "0.01", SettlementState.Partial)]
    [InlineData("100", "0", SettlementState.Settled)]
    [InlineData("100", "-5", SettlementState.Credit)]
    [InlineData("-100", "-100", SettlementState.Credit)]
    [InlineData("-100", "0", SettlementState.Settled)]
    public void The_state_follows_what_is_open(string amount, string open, SettlementState state) => Assert.Equal(state, SettlementRules.StateOf(Dec(amount), Dec(open)));

    [Fact]
    public void Money_goes_to_the_first_item_first_and_the_rest_stays()
    {
        Assert.Equal(["100/0", "50/0", "0/0"], Spread(150m, new(100m), new(80m), new(20m)));
        Assert.Equal(["100/0", "80/0", "20/0", "rest 5"], Spread(205m, new(100m), new(80m), new(20m)));
        Assert.Equal(["rest 5"], Spread(5m));
        Assert.Equal(["0/0"], Spread(0m, new SettlementTarget(10m)));
    }

    [Fact]
    public void A_little_less_is_the_cash_discount_when_it_settles_everything()
    {
        // both to the cent, a part of the second one's, and only the first is reached
        Assert.Equal(["98/2", "196/4"], Spread(294m, new(100m, 2m), new(200m, 4m)));
        Assert.Equal(["98/2", "197/3"], Spread(295m, new(100m, 2m), new(200m, 4m)));
        Assert.Equal(["98/2", "0/0"], Spread(98m, new(100m, 2m), new(200m, 4m)));

        // too little for the discount: a part payment
        Assert.Equal(["97/0"], Spread(97m, new SettlementTarget(100m, 2m)));
        Assert.Equal(["100/0"], Spread(100m, new SettlementTarget(100m, 2m)));
    }

    [Fact]
    public void Shares_and_rest_add_up_whatever_is_paid()
    {
        SettlementTarget[] targets = [new(100m, 2m), new(33.33m), new(0.07m, 0.01m), new(250m, 7.5m)];
        for (var cents = 0m; cents <= 40000m; cents += 37m)
        {
            var amount = cents / 100m;
            var (shares, rest) = SettlementRules.Spread(amount, targets);
            Assert.Equal(amount, shares.Sum(s => s.Amount) + rest);
            Assert.Equal(targets.Length, shares.Count);
            for (var i = 0; i < targets.Length; i++)
            {
                Assert.InRange(shares[i].Amount, 0m, targets[i].Open);
                Assert.InRange(shares[i].Discount, 0m, targets[i].Discount);
                Assert.True(shares[i].Discount == 0m || shares[i].Amount + shares[i].Discount == targets[i].Open, $"{amount}: {i}");
            }
        }
    }

    [Theory]
    [InlineData("100", "-30", "30")]
    [InlineData("20", "-30", "20")]
    [InlineData("0", "-30", "0")]
    [InlineData("-5", "-30", "0")]
    [InlineData("100", "0", "0")]
    public void A_credit_note_goes_against_its_invoice_as_far_as_that_is_open(string invoice, string credit, string own) =>
        Assert.Equal(Dec(own), SettlementRules.OwnOffset(Dec(invoice), Dec(credit)));

    private static List<string> Spread(decimal amount, params SettlementTarget[] targets)
    {
        var (shares, rest) = SettlementRules.Spread(amount, targets);
        var texts = shares.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Amount:0.##}/{s.Discount:0.##}")).ToList();
        if (rest != 0m)
        {
            texts.Add(string.Create(CultureInfo.InvariantCulture, $"rest {rest:0.##}"));
        }

        return texts;
    }

    private static decimal Dec(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);
}
