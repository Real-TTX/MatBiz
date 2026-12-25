using MatBiz.Domain.Items;

namespace MatBiz.Domain.Tests.Items;

/// <summary>The pure rules of items (V-02): GTIN, margin and gross price, the price that fits (port of generation 2's <c>ProductRulesTests</c>).</summary>
public sealed class ItemRulesTests
{
    [Theory]
    [InlineData("4006381333931", true)]
    [InlineData("4006 3813 3393 1", true)]
    [InlineData("96385074", true)]
    [InlineData("036000291452", true)]
    [InlineData("10012345678902", true)]
    [InlineData("4006381333932", false)]
    [InlineData("400638133393", false)]
    [InlineData("ABCDEFGH", false)]
    [InlineData("", false)]
    public void Gtin_checks_length_and_check_digit(string text, bool valid) => Assert.Equal(valid, Gtin.IsValid(text));

    [Fact]
    public void Margin_and_gross_price()
    {
        Assert.Equal(40.0m, ItemMath.Margin(10.00m, 6.00m));
        Assert.Equal(11.90m, ItemMath.Convert(10.00m, PriceMode.Net, PriceMode.Gross, 19m));
        Assert.Equal(100.00m, ItemMath.Convert(119.00m, PriceMode.Gross, PriceMode.Net, 19m));

        // rounded once: 1.0270 * 1.19 = 1.22213, not 1.03 * 1.19 = 1.2257
        Assert.Equal(1.22m, ItemMath.Convert(1.0270m, PriceMode.Net, PriceMode.Gross, 19m));
        Assert.Equal(42.5m, ItemMath.Convert(42.5m, PriceMode.Gross, PriceMode.Gross, 19m));

        // at 0 % nothing is turned, so nothing is rounded
        Assert.Equal(1.0270m, ItemMath.Convert(1.0270m, PriceMode.Net, PriceMode.Gross, 0m));
        Assert.Equal(1.0270m, ItemMath.Convert(1.0270m, PriceMode.Gross, PriceMode.Net, 0m));
        Assert.Null(ItemMath.Margin(null, 6.00m));
        Assert.Null(ItemMath.Margin(0m, 1m));
        Assert.Null(ItemMath.Margin(10m, null));

        // one place, a half away from zero: (3 - 2) / 3 = 33.33… %
        Assert.Equal(33.3m, ItemMath.Margin(3m, 2m));
    }

    [Fact]
    public void The_lowest_fitting_price_wins()
    {
        var day = new DateOnly(2026, 12, 22);
        PriceTier[] tiers =
        [
            new(10m, 13.00m),
            new(1m, 12.00m, "haendler"),
            new(1m, 5.00m, null, new DateOnly(2020, 1, 1), new DateOnly(2020, 12, 31)),
        ];

        Assert.Equal(15.00m, PriceRules.Resolve(15.00m, tiers, 1m, null, day));
        Assert.Equal(13.00m, PriceRules.Resolve(15.00m, tiers, 10m, null, day));
        Assert.Equal(12.00m, PriceRules.Resolve(15.00m, tiers, 1m, "haendler", day));
        Assert.Equal(12.00m, PriceRules.Resolve(15.00m, tiers, 50m, "haendler", day));

        // the expired tier counts on a day of its period; the base price alone without a fitting tier
        Assert.Equal(5.00m, PriceRules.Resolve(15.00m, tiers, 1m, null, new DateOnly(2020, 6, 1)));
        Assert.Null(PriceRules.Resolve(null, [], 1m, null, day));
        Assert.Equal(13.00m, PriceRules.Resolve(null, tiers, 10m, null, day));

        // which tier gave the price: none when the base price is as low
        Assert.Null(PriceRules.Choose(15.00m, tiers, 1m, null, day).Tier);
        Assert.Equal(tiers[1], PriceRules.Choose(15.00m, tiers, 1m, "haendler", day).Tier);
        Assert.Null(PriceRules.Choose(12.00m, tiers, 1m, "haendler", day).Tier);
    }

    [Fact]
    public void A_tier_needs_a_quantity_a_price_and_an_end_after_its_start()
    {
        Assert.Null(PriceRules.Problem(new PriceTier(1m, 0m)));
        Assert.Equal("MinQuantity", PriceRules.Problem(new PriceTier(0m, 1m)));
        Assert.Equal("Price", PriceRules.Problem(new PriceTier(1m, -1m)));
        Assert.Equal("ValidTo", PriceRules.Problem(new PriceTier(1m, 1m, null, new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 31))));
    }
}
