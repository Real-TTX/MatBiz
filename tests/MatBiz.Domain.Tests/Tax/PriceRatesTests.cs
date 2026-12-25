using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>The rates a price is turned with, and the day whose rate counts (R-07).</summary>
public sealed class PriceRatesTests
{
    private static readonly TaxProfile De = TaxProfiles.Germany;

    private static readonly DateOnly Day = new(2026, 12, 25);

    /// <summary>20 % from 2027 on.</summary>
    private static readonly TaxProfile Rising = De.WithOwn(rates: [new TaxRate("DE", "standard", 20m, new DateOnly(2027, 1, 1), null)]);

    [Theory]
    [InlineData(false, "449.00", "Gross", "Net", "377.31")]
    [InlineData(false, "377.31", "Net", "Gross", "449.00")]
    [InlineData(false, "449.00", "Gross", "Gross", "449.00")]
    [InlineData(true, "449.00", "Gross", "Net", "449.00")]
    [InlineData(true, "449.00", "Net", "Gross", "449.00")]
    [InlineData(true, "0.0450", "Gross", "Net", "0.0450")] // nothing is turned, so nothing is rounded
    public void A_small_business_has_one_price(bool small, string price, string from, string to, string expected) =>
        Assert.Equal(Inv.Dec(expected), new PriceRates(De, small, Day).Convert(Inv.Dec(price), Enum.Parse<PriceMode>(from), Enum.Parse<PriceMode>(to), "standard"));

    [Fact]
    public void Any_price_stays_for_a_small_business_and_is_turned_at_the_rate_for_the_others()
    {
        var random = new Random(7);
        foreach (var rateClass in new[] { "standard", "reduced", "zero" })
        {
            var percent = De.Rate(rateClass, Day)!.Percent;
            for (var i = 0; i < 500; i++)
            {
                var price = random.Next(1, 90_000_000) / 10_000m;
                foreach (var (from, to) in new[] { (PriceMode.Net, PriceMode.Gross), (PriceMode.Gross, PriceMode.Net), (PriceMode.Net, PriceMode.Net), (PriceMode.Gross, PriceMode.Gross) })
                {
                    Assert.Equal(price, new PriceRates(De, true, Day).Convert(price, from, to, rateClass));
                    var expected = from == to || percent == 0m ? price
                        : Math.Round(to == PriceMode.Gross ? price * (100m + percent) / 100m : price * 100m / (100m + percent), 2, MidpointRounding.AwayFromZero);
                    Assert.Equal(expected, new PriceRates(De, false, Day).Convert(price, from, to, rateClass));
                }
            }
        }
    }

    [Fact]
    public void Without_a_rate_there_is_no_price()
    {
        var before = new PriceRates(De, false, new DateOnly(2020, 12, 31));
        Assert.Null(before.Convert(10m, PriceMode.Net, PriceMode.Gross, "standard"));
        Assert.Equal(10m, before.Convert(10m, PriceMode.Net, PriceMode.Net, "standard"));
        Assert.Null(new PriceRates(De, false, Day).Of(null));
        Assert.Equal(10m, (before with { SmallBusiness = true }).Convert(10m, PriceMode.Net, PriceMode.Gross, "standard"));
    }

    [Theory]
    [InlineData(null, null, "2026-12-01", 19)]
    [InlineData("2027-01-02", null, "2027-01-02", 20)]
    [InlineData("2026-12-16", "2027-01-15", "2027-01-15", 20)]
    [InlineData("2026-12-16", "2026-12-31", "2026-12-31", 19)]
    [InlineData(null, "2027-01-15", "2027-01-15", 20)]
    public void The_last_day_of_supply_says_the_rate(string? from, string? to, string day, int percent)
    {
        DateOnly? Of(string? text) => text is null ? null : DateOnly.Parse(text, Inv.Culture);
        var date = new DateOnly(2026, 12, 1);
        var supply = SupplyDay.Of(date, Of(from), Of(to));
        Assert.Equal(Of(day), supply);
        Assert.Equal(percent, TaxEngine.Decide(Rising, TaxCaseKeys.Taxable, "standard", supply).Value!.Percent);
        Assert.Equal(supply, TaxDay.OfSale(Domain.Documents.DocumentKind.Regular, date, Of(from), Of(to)));
    }

    [Theory]
    [InlineData("taxable", "standard", "2026-12-16", "2027-01-15", true)]
    [InlineData("taxable", "standard", "2026-12-16", "2027-01-01", true)]
    [InlineData("taxable", "standard", "2026-12-16", "2026-12-31", false)]
    [InlineData("taxable", "standard", "2027-01-01", "2027-01-31", false)]
    [InlineData("taxable", "standard", "2027-01-15", "2026-12-16", false)]
    [InlineData("taxable", "reduced", "2026-12-16", "2027-01-15", false)]
    [InlineData("export", "standard", "2026-12-16", "2027-01-15", false)] // no tax, no change
    [InlineData("small-business", "standard", "2026-12-16", "2027-01-15", false)]
    [InlineData("taxable", "nothing", "2026-12-16", "2027-01-15", false)]
    public void A_change_of_the_rate_within_the_period_is_seen(string taxCase, string rateClass, string from, string to, bool changes) =>
        Assert.Equal(changes, TaxEngine.RateChanges(Rising, taxCase, rateClass, DateOnly.Parse(from, Inv.Culture), DateOnly.Parse(to, Inv.Culture)));

    [Fact]
    public void A_rate_that_comes_and_goes_within_the_period_is_a_change_too()
    {
        var once = De.WithOwn(rates: [new TaxRate("DE", "standard", 16m, new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31))]);
        Assert.True(TaxEngine.RateChanges(once, TaxCaseKeys.Taxable, "standard", new DateOnly(2026, 6, 15), new DateOnly(2026, 8, 15)));
        Assert.False(TaxEngine.RateChanges(once, TaxCaseKeys.Taxable, "standard", new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 15)));
    }
}
