using MatBiz.Host.Connections;

namespace MatBiz.Tests.Connections;

/// <summary>What counts as an address of a MatCloud, as a code and as a name (C-04): the server itself goes there, so nothing but plain addresses on the web.</summary>
public sealed class CloudAddressTests
{
    [Theory]
    [InlineData("https://matcloud.info", "https://matcloud.info")]
    [InlineData("  https://matcloud.info/  ", "https://matcloud.info")]
    [InlineData("HTTPS://Cloud.Example.test", "https://cloud.example.test")]
    [InlineData("http://localhost:8443/cloud/", "http://localhost:8443/cloud")]
    [InlineData("https://[::1]:5001", "https://[::1]:5001")]
    public void An_address_on_the_web_is_kept_without_the_slash_at_its_end(string typed, string kept) => Assert.Equal(kept, CloudAddress.Server(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("matcloud.info")]
    [InlineData("/api/v1")]
    [InlineData("//matcloud.info")]
    [InlineData("https:matcloud.info")]
    [InlineData("https://")]
    [InlineData("ftp://matcloud.info")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://admin@matcloud.info")]
    [InlineData("https://admin:geheim@matcloud.info")]
    [InlineData("https://matcloud.info@other.test")]
    [InlineData("https://matcloud.info\\@other.test")]
    [InlineData("https://matcloud.info?x=1")]
    [InlineData("https://matcloud.info/?")]
    [InlineData("https://matcloud.info/#top")]
    public void Anything_else_is_no_address(string? typed) => Assert.Null(CloudAddress.Server(typed));

    [Fact]
    public void An_address_that_is_too_long_is_none() => Assert.Null(CloudAddress.Server("https://matcloud.info/" + new string('a', CloudAddress.MaxLength)));

    [Theory]
    [InlineData("https://cloud.test/Connect?code=WXYZ-1234", "https://cloud.test/Connect?code=WXYZ-1234")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/Connect", null)]
    [InlineData("https://a:b@cloud.test/Connect", null)]
    [InlineData(null, null)]
    public void The_link_to_the_confirmation_leads_to_the_web_only(string? sent, string? link) => Assert.Equal(link, CloudAddress.Page(sent));

    [Theory]
    [InlineData("WXYZ-1234", true)]
    [InlineData("ABC", false)]
    [InlineData("<b>WXYZ</b>", false)]
    [InlineData("WXYZ 1234", false)]
    [InlineData(null, false)]
    public void A_code_is_letters_digits_and_dashes(string? sent, bool kept) => Assert.Equal(kept ? sent : null, CloudAddress.Code(sent));

    [Fact]
    public void A_name_is_cut_and_has_no_control_characters()
    {
        Assert.Equal("Muster GmbH", CloudAddress.Name(" Muster\r\n GmbH\0"));
        Assert.Equal(CloudAddress.MaxNameLength, CloudAddress.Name(new string('x', 5000))!.Length);
        Assert.Null(CloudAddress.Name(" \t"));
        Assert.Null(CloudAddress.Name(null));
    }
}
