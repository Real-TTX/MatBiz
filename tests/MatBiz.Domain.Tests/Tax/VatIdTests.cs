using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Tax;

public sealed class VatIdTests
{
    [Theory]
    [InlineData("de 123.456.789", "DE123456789")]
    [InlineData(" FR 12 345678901 ", "FR12345678901")]
    [InlineData("atu12345678", "ATU12345678")]
    [InlineData(null, "")]
    public void A_number_is_normalized(string? input, string expected)
    {
        Assert.Equal(expected, VatId.Normalize(input));
    }

    [Theory]
    [InlineData("de 123.456.789", "DE")]
    [InlineData("EL123456789", "GR")]
    [InlineData("el 123456789", "GR")]
    [InlineData("D", null)]
    [InlineData(null, null)]
    public void The_country_is_the_first_two_characters(string? input, string? expected)
    {
        Assert.Equal(expected, VatId.Country(input));
    }

    [Theory]
    [InlineData("DE123456789", true)]
    [InlineData("de 123.456.789", true)]
    [InlineData("ATU12345678", true)]
    [InlineData("EL123456789", true)]
    [InlineData("NL12", true)]
    [InlineData("FR123456789012", true)]
    [InlineData("FR1234567890123", false)]
    [InlineData("DE", false)]
    [InlineData("DE1", false)]
    [InlineData("1E123456789", false)]
    [InlineData("DE123-456", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_plausible_form_passes(string? input, bool expected)
    {
        Assert.Equal(expected, VatId.IsPlausible(input));
    }

    [Fact]
    public void Greece_is_in_the_eu_with_both_codes()
    {
        Assert.True(EuCountries.Contains("GR"));
        Assert.True(EuCountries.Contains("el"));
        Assert.False(EuCountries.Contains("CH"));
        Assert.False(EuCountries.Contains(null));
    }
}
