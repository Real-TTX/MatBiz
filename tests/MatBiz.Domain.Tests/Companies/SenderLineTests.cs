using MatBiz.Domain.Companies;

namespace MatBiz.Domain.Tests.Companies;

public sealed class SenderLineTests
{
    [Fact]
    public void Name_street_and_place_are_joined_by_a_dot()
    {
        Assert.Equal(
            "Klangwerk HiFi GmbH \u00b7 Speicherstra\u00dfe 12 \u00b7 20457 Hamburg",
            SenderLine.Build("Klangwerk HiFi GmbH", "Speicherstra\u00dfe 12", "20457", "Hamburg"));
    }

    [Theory]
    [InlineData("Nordlicht", null, "20457", "Hamburg", "Nordlicht \u00b7 20457 Hamburg")]
    [InlineData("Nordlicht", "Weg 1", null, "Hamburg", "Nordlicht \u00b7 Weg 1 \u00b7 Hamburg")]
    [InlineData("Nordlicht", "Weg 1", "20457", " ", "Nordlicht \u00b7 Weg 1 \u00b7 20457")]
    [InlineData("Nordlicht", " ", " ", null, "Nordlicht")]
    [InlineData(null, "Weg 1", "20457", "Hamburg", "Weg 1 \u00b7 20457 Hamburg")]
    [InlineData(" Nordlicht ", " Weg 1 ", " 20457 ", " Hamburg ", "Nordlicht \u00b7 Weg 1 \u00b7 20457 Hamburg")]
    [InlineData(null, null, null, null, "")]
    public void Empty_parts_drop_out(string? name, string? street, string? postalCode, string? city, string expected)
    {
        Assert.Equal(expected, SenderLine.Build(name, street, postalCode, city));
    }
}
