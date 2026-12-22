using MatBiz.Domain.Companies;

namespace MatBiz.Domain.Tests.Companies;

public sealed class SlugTests
{
    [Theory]
    [InlineData("Klangwerk HiFi GmbH", "klangwerk-hifi-gmbh")]
    [InlineData("M\u00fcller & S\u00f6hne GmbH", "mueller-soehne-gmbh")]
    [InlineData("Gro\u00dfhandel \u00c4pfel", "grosshandel-aepfel")]
    [InlineData("  Caf\u00e9 Cr\u00e8me  ", "cafe-creme")]
    [InlineData("A--B__C", "a-b-c")]
    [InlineData("-Hallo-", "hallo")]
    [InlineData("4711 Duft", "4711-duft")]
    [InlineData("!!!", Slug.Fallback)]
    [InlineData("", Slug.Fallback)]
    [InlineData(null, Slug.Fallback)]
    public void A_slug_is_made_from_the_name(string? name, string expected)
    {
        Assert.Equal(expected, Slug.From(name));
        Assert.True(Slug.IsValid(Slug.From(name)));
    }

    [Fact]
    public void A_slug_has_at_most_sixty_characters_and_no_dash_at_the_end()
    {
        var slug = Slug.From(new string('a', 59) + " b c");

        Assert.Equal(59, slug.Length);
        Assert.Equal(new string('a', 59), slug);
        Assert.Equal(Slug.MaxLength, Slug.From(new string('x', 200)).Length);
    }

    [Theory]
    [InlineData("klangwerk", true)]
    [InlineData("klangwerk-hifi-2", true)]
    [InlineData("a", true)]
    [InlineData("Klangwerk", false)]
    [InlineData("klang--werk", false)]
    [InlineData("-klangwerk", false)]
    [InlineData("klangwerk-", false)]
    [InlineData("klang werk", false)]
    [InlineData("m\u00fcller", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_slug_is_valid(string? slug, bool expected) => Assert.Equal(expected, Slug.IsValid(slug));

    [Fact]
    public void Sixty_one_characters_are_too_many() => Assert.False(Slug.IsValid(new string('a', 61)));

    [Fact]
    public void A_taken_slug_gets_a_number_and_stays_valid()
    {
        Assert.Equal("klangwerk", Slug.Numbered("klangwerk", 1));
        Assert.Equal("klangwerk-2", Slug.Numbered("klangwerk", 2));

        var long60 = new string('a', 58) + "-b";
        var numbered = Slug.Numbered(long60, 12);
        Assert.Equal(Slug.MaxLength, numbered.Length);
        Assert.EndsWith("a-12", numbered, StringComparison.Ordinal);
        Assert.True(Slug.IsValid(numbered));
    }
}
