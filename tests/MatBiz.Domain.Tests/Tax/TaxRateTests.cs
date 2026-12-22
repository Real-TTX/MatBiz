using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Tax;

public sealed class TaxRateTests
{
    private static readonly TaxProfile De = TaxProfiles.Germany;

    [Theory]
    [InlineData("standard", "2026-12-13", "19", null)]
    [InlineData("reduced", "2026-12-13", "7", null)]
    [InlineData("zero", "2026-12-13", "0", null)]
    [InlineData("restaurant-food", "2025-12-31", "19", null)]
    [InlineData("restaurant-food", "2026-01-01", "7", null)]
    [InlineData("standard", "2020-12-31", null, "tax_rate_missing")]
    [InlineData("luxury", "2026-12-13", null, "tax_class_unknown")]
    public void The_rate_follows_the_date_of_supply(string rateClass, string date, string? percent, string? problem)
    {
        var result = TaxEngine.Decide(De, TaxCaseKeys.Taxable, rateClass, DateOnly.Parse(date, Inv.Culture));

        if (problem is null)
        {
            Assert.True(result.IsOk, result.Problem?.Code);
            Assert.Equal(Inv.Dec(percent!), result.Value!.Percent);
            Assert.Equal(Inv.Dec(percent!), De.Rate(rateClass, DateOnly.Parse(date, Inv.Culture))!.Percent);
        }
        else
        {
            Assert.False(result.IsOk);
            Assert.Equal(problem, result.Problem!.Code);
            Assert.Null(De.Rate(rateClass, DateOnly.Parse(date, Inv.Culture)));
        }
    }

    [Fact]
    public void Overlapping_rates_of_one_class_are_refused()
    {
        TaxRate[] rates =
        [
            new("DE", "standard", 19m, new DateOnly(2021, 1, 1), null),
            new("DE", "standard", 16m, new DateOnly(2026, 7, 1), new DateOnly(2026, 12, 31)),
        ];

        Assert.Throws<ArgumentException>(() => new TaxProfile("DE", "EUR", 0.01m, rates, [], []));
        Assert.Throws<ArgumentException>(() => De.With(rates: [new("DE", "reduced", 5m, new DateOnly(2025, 6, 1), null)]));
    }

    [Fact]
    public void Rates_that_follow_each_other_and_rates_of_other_countries_are_fine()
    {
        var profile = new TaxProfile("DE", "EUR", 0.01m,
        [
            new("DE", "standard", 16m, new DateOnly(2020, 7, 1), new DateOnly(2020, 12, 31)),
            new("DE", "standard", 19m, new DateOnly(2021, 1, 1), null),
            new("FR", "standard", 20m, new DateOnly(2021, 1, 1), null),
        ], [], []);

        Assert.Equal(16m, profile.Rate("standard", new DateOnly(2020, 12, 31))!.Percent);
        Assert.Equal(19m, profile.Rate("standard", new DateOnly(2021, 1, 1))!.Percent);
        Assert.Equal(20m, profile.Rate("standard", new DateOnly(2021, 1, 1), "fr")!.Percent);
        Assert.Null(profile.Rate("standard", new DateOnly(2021, 1, 1), "IT"));
    }

    [Fact]
    public void A_rate_that_ends_before_it_starts_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new TaxProfile("DE", "EUR", 0.01m,
            [new TaxRate("DE", "standard", 19m, new DateOnly(2021, 1, 1), new DateOnly(2020, 12, 31))], [], []));
    }
}
