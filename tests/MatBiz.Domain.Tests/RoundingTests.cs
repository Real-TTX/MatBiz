using MatBiz.Domain;

namespace MatBiz.Domain.Tests;

public sealed class RoundingTests
{
    [Theory]
    [InlineData("0.125", 2, "0.13")]
    [InlineData("0.124", 2, "0.12")]
    [InlineData("-0.125", 2, "-0.13")]
    [InlineData("2.345", 2, "2.35")]
    [InlineData("2.5", 0, "3")]
    [InlineData("3.5", 0, "4")]
    [InlineData("-2.5", 0, "-3")]
    [InlineData("1.0005", 3, "1.001")]
    [InlineData("10", 2, "10")]
    public void A_half_goes_away_from_zero(string value, int digits, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            Rounding.Commercial(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), digits));
    }

    [Fact]
    public void Money_has_two_places_by_default()
    {
        Assert.Equal(19.99m, Rounding.Commercial(19.985m));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(29)]
    public void Digits_outside_the_range_are_refused(int digits)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Rounding.Commercial(1m, digits));
    }
}
