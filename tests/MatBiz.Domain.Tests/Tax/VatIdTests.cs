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

    [Theory]
    [InlineData("DE318204667", true)]
    [InlineData("de 318.204.667", true)]
    [InlineData("DE31820466", false)]
    [InlineData("DE3182046677", false)]
    [InlineData("DE31820466A", false)]
    [InlineData("ATU12345678", true)]
    [InlineData("FR12345678901", true)]
    [InlineData("NL12", true)]
    [InlineData("FR1234567890123", false)]
    [InlineData("D", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_company_number_looks_valid_with_nine_digits_for_germany(string? input, bool expected)
    {
        Assert.Equal(expected, VatId.LooksValid(input));
    }

    // X-04: the UID-Nummer of Austria is "U" and eight digits; the Swiss UID is "CHE" and nine digits, MWST/TVA/IVA after it when registered.
    [Theory]
    [InlineData("ATU12345678", "ATU12345678", true)]
    [InlineData("atu 1234 5678", "ATU12345678", true)]
    [InlineData("AT12345678", "AT12345678", false)]
    [InlineData("ATU1234567", "ATU1234567", false)]
    [InlineData("CHE-123.456.789 MWST", "CHE123456789MWST", true)]
    [InlineData("che-123.456.789 tva", "CHE123456789TVA", true)]
    [InlineData("CHE123456789", "CHE123456789", true)]
    [InlineData("CHE-123.456.78 MWST", "CHE12345678MWST", false)]
    [InlineData("CH123456789", "CH123456789", false)]
    public void Austrian_and_swiss_numbers_have_their_form(string input, string normalized, bool looksValid)
    {
        Assert.Equal(normalized, VatId.Normalize(input));
        Assert.Equal(looksValid, VatId.LooksValid(input));
        Assert.Equal(input.Trim()[..2].ToUpperInvariant(), VatId.Country(input));
    }

    [Theory]
    [InlineData("CHE123456789MWST", "CHE-123.456.789 MWST")]
    [InlineData("che-123.456.789 tva", "CHE-123.456.789 TVA")]
    [InlineData("CHE123456789", "CHE-123.456.789")]
    [InlineData("ATU12345678", "ATU12345678")]
    [InlineData(" DE318204667 ", "DE318204667")]
    [InlineData("CHE12345678", "CHE12345678")]
    [InlineData(null, "")]
    public void A_number_is_printed_in_its_official_form(string? input, string expected)
    {
        Assert.Equal(expected, VatId.Format(input));
    }

    [Theory]
    [InlineData("CHE-123.456.789", true, "CHE-123.456.789 MWST")]
    [InlineData("CHE-123.456.789", false, "CHE-123.456.789")]
    [InlineData("CHE-123.456.789 TVA", true, "CHE-123.456.789 TVA")]
    [InlineData("DE318204667", true, "DE318204667")]
    public void A_company_that_charges_mwst_prints_its_number_with_the_suffix(string input, bool registered, string expected)
    {
        Assert.Equal(expected, VatId.Format(input, registered));
    }

    [Theory]
    [InlineData("CHE-123.456.789 MWST", "CHE123456789", true)]
    [InlineData("che-123.456.789", "CHE-123.456.789 IVA", true)]
    [InlineData("CHE-123.456.789 TVA", "CHE-123.456.789 MWST", true)]
    [InlineData("CHE-123.456.789 MWST", "CHE-123.456.780 MWST", false)]
    [InlineData("EL123456789", "GR 123456789", true)]
    [InlineData("EL123456789", "DE123456789", false)]
    [InlineData("DE 318204667", "de318204667", true)]
    [InlineData("DE318204667", "DE318204668", false)]
    [InlineData("", null, false)]
    public void One_number_can_be_written_in_two_ways(string? a, string? b, bool same)
    {
        Assert.Equal((same, same), (VatId.Same(a, b), VatId.Same(b, a)));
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
