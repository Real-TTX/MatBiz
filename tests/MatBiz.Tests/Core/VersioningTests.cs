using MatBiz.Core.Security;
using MatBiz.Core.Versioning;

namespace MatBiz.Tests.Core;

public sealed class VersioningTests
{
    [Theory]
    [InlineData("1.2.3", 1, 2, 3, null)]
    [InlineData("v2.0", 2, 0, 0, null)]
    [InlineData("1.0.0-beta.1+sha.abc", 1, 0, 0, "beta.1")]
    public void Versions_are_read(string text, int major, int minor, int patch, string? pre)
    {
        Assert.True(SemVersion.TryParse(text, out var v));
        Assert.Equal(new SemVersion(major, minor, patch, pre), v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.2.3.4")]
    [InlineData("eins")]
    [InlineData("1.0-")]
    public void Wrong_versions_are_refused(string text) => Assert.False(SemVersion.TryParse(text, out _));

    [Fact]
    public void A_prerelease_is_lower_than_its_release()
    {
        Assert.True(SemVersion.Parse("1.0.0-rc.1") < SemVersion.Parse("1.0.0"));
        Assert.True(SemVersion.Parse("1.10.0") > SemVersion.Parse("1.9.9"));
    }

    [Theory]
    [InlineData(">=1.0 <2.0", "1.0.0", true)]
    [InlineData(">=1.0 <2.0", "1.9.7", true)]
    [InlineData(">=1.0 <2.0", "2.0.0", false)]
    [InlineData("^1.2", "1.5.0", true)]
    [InlineData("^1.2", "1.1.0", false)]
    [InlineData("^1.2", "2.0.0", false)]
    [InlineData("~1.2", "1.2.9", true)]
    [InlineData("~1.2", "1.3.0", false)]
    [InlineData("1.0.0", "1.0.0", true)]
    [InlineData("*", "7.0.0", true)]
    public void Ranges_contain_what_they_say(string range, string version, bool contained)
        => Assert.Equal(contained, VersionRange.Parse(range).Contains(SemVersion.Parse(version)));

    [Fact]
    public void A_password_hash_verifies_only_its_password()
    {
        var hash = PasswordHasher.Hash("Geheim-2026!");
        Assert.True(PasswordHasher.Verify("Geheim-2026!", hash));
        Assert.False(PasswordHasher.Verify("geheim-2026!", hash));
        Assert.False(PasswordHasher.NeedsRehash(hash));
        Assert.NotEqual(hash, PasswordHasher.Hash("Geheim-2026!"));
    }
}
