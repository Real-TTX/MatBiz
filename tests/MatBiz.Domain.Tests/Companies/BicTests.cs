using MatBiz.Domain.Companies;

namespace MatBiz.Domain.Tests.Companies;

public sealed class BicTests
{
    [Theory]
    [InlineData("HASPDEHHXXX", true)]
    [InlineData("haspdehh", true)]
    [InlineData("COBA DE FF", true)]
    [InlineData("DEUTDEDB110", true)]
    [InlineData("HASPDEH", false)]
    [InlineData("HASPDEHHXX", false)]
    [InlineData("HASPDEHHXXXX", false)]
    [InlineData("HAS1DEHHXXX", false)]
    [InlineData("HASPD1HHXXX", false)]
    [InlineData("HASPDEHH-XX", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_bic_has_eight_or_eleven_characters(string? bic, bool expected) => Assert.Equal(expected, Bic.IsValid(bic));

    [Fact]
    public void A_bic_is_stored_in_upper_case_without_spaces() => Assert.Equal("COBADEFF", Bic.Normalize(" coba de ff "));
}
