using MatBiz.Domain.Companies;

namespace MatBiz.Domain.Tests.Companies;

public sealed class IbanTests
{
    [Theory]
    [InlineData("DE89370400440532013000")]
    [InlineData("DE34200505501234567890")]
    [InlineData("GB82WEST12345698765432")]
    [InlineData("NO9386011117947")]
    [InlineData("AT611904300234573201")]
    [InlineData("CH9300762011623852957")]
    public void A_valid_check_sum_passes(string iban) => Assert.True(Iban.IsValid(iban));

    [Theory]
    [InlineData("DE89370400440532013001")]
    [InlineData("DE88370400440532013000")]
    [InlineData("GB82WEST12345698765433")]
    public void A_wrong_check_sum_is_refused(string iban) => Assert.False(Iban.IsValid(iban));

    [Theory]
    [InlineData("DE89 3704 0044 0532 0130 00")]
    [InlineData("  DE89 3704-0044.0532 0130 00 ")]
    [InlineData("de89 3704 0044 0532 0130 00")]
    [InlineData("de89370400440532013000")]
    public void Spaces_and_small_letters_do_not_matter(string iban)
    {
        Assert.True(Iban.IsValid(iban));
        Assert.Equal("DE89370400440532013000", Iban.Normalize(iban));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("DE89")]
    [InlineData("DE8937040044053201300")]
    [InlineData("8989370400440532013000")]
    [InlineData("DEXX370400440532013000")]
    [InlineData("DE89370400440532013000\u00e4")]
    [InlineData("DE89370400440532013000123456789012345")]
    public void Anything_else_is_refused(string? iban) => Assert.False(Iban.IsValid(iban));

    [Fact]
    public void An_iban_is_printed_in_groups_of_four()
    {
        Assert.Equal("DE34 2005 0550 1234 5678 90", Iban.Format("de34200505501234567890"));
        Assert.Equal(string.Empty, Iban.Format(null));
    }

    [Fact]
    public void The_iban_of_the_sample_company_is_valid() => Assert.True(Iban.IsValid("DE34 2005 0550 1234 5678 90"));
}
