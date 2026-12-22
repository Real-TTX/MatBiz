using System.Text;
using MatBiz.Host.Accounts.Security;

namespace MatBiz.Tests.Accounts;

/// <summary>The codes of the second step (port of generation 2's <c>TotpTests</c>).</summary>
public sealed class TotpTests
{
    // RFC 6238, appendix B: the secret "12345678901234567890" (SHA-1); the 6 digits are the last six of the 8 digit values of the table.
    private static readonly string Secret = Totp.Base32Encode(Encoding.ASCII.GetBytes("12345678901234567890"));

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1111111111L, "050471")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    public void The_codes_are_the_ones_of_the_standard(long seconds, string expected) =>
        Assert.Equal(expected, Totp.Code(Secret, seconds / Totp.StepSeconds));

    [Fact]
    public void A_code_works_once_and_a_neighbouring_step_is_tolerated()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1234567890);
        var step = Totp.StepOf(now);
        Assert.Equal(step, Totp.Verify(Secret, "005924", now, 0));
        Assert.Null(Totp.Verify(Secret, "005924", now, step));
        Assert.Equal(step, Totp.Verify(Secret, "005 924", now.AddSeconds(25), 0));
        Assert.Null(Totp.Verify(Secret, "005924", now.AddSeconds(120), 0));
        Assert.Null(Totp.Verify(Secret, "12345", now, 0));
        Assert.Null(Totp.Verify(Secret, null, now, 0));
    }

    [Fact]
    public void A_new_secret_is_base32_and_can_be_read_back()
    {
        var secret = Totp.NewSecret();
        Assert.Matches("^[A-Z2-7]+$", secret);
        Assert.Equal(20, Totp.Base32Decode(secret).Length);
        Assert.StartsWith("otpauth://totp/MatBiz:sarah%40example.test?secret=" + secret, Totp.Uri("MatBiz", "sarah@example.test", secret), StringComparison.Ordinal);
    }
}

/// <summary>The hash of a password (port of generation 2).</summary>
public sealed class PasswordHasherTests
{
    [Fact]
    public void A_password_hash_verifies_only_its_password()
    {
        var hash = PasswordHasher.Hash("Geheim-2026!");
        Assert.True(PasswordHasher.Verify("Geheim-2026!", hash));
        Assert.False(PasswordHasher.Verify("geheim-2026!", hash));
        Assert.False(PasswordHasher.NeedsRehash(hash));
        Assert.NotEqual(hash, PasswordHasher.Hash("Geheim-2026!"));
        Assert.StartsWith("v1.210000.", hash, StringComparison.Ordinal);
        Assert.False(PasswordHasher.Verify("Geheim-2026!", null));
        Assert.False(PasswordHasher.Verify("Geheim-2026!", "v1.x.y.z"));
    }

    [Fact]
    public void An_older_cost_asks_for_a_new_hash()
    {
        var old = PasswordHasher.Hash("Geheim-2026!", 1000);

        Assert.True(PasswordHasher.Verify("Geheim-2026!", old));
        Assert.True(PasswordHasher.NeedsRehash(old));
        Assert.True(PasswordHasher.NeedsRehash("v0.210000.a.b"));
        Assert.False(PasswordHasher.NeedsRehash(PasswordHasher.Hash("Geheim-2026!")));
    }
}

/// <summary>What a password must be, and how an address is kept.</summary>
public sealed class PasswordRulesTests
{
    [Theory]
    [InlineData(null, "account.Error.PasswordShort")]
    [InlineData("", "account.Error.PasswordShort")]
    [InlineData("123456789", "account.Error.PasswordShort")]
    [InlineData("Jana@Klangwerk.example", "account.Error.PasswordIsEmail")]
    [InlineData("1234567890", null)]
    [InlineData("Start12345", null)]
    public void A_password_has_ten_characters_and_is_not_the_address(string? password, string? key) =>
        Assert.Equal(key, PasswordRules.Check(password, "jana@klangwerk.example"));

    [Fact]
    public void An_address_is_trimmed_and_small()
    {
        Assert.Equal("jana@klangwerk.example", EmailAddress.Normalize("  Jana@Klangwerk.EXAMPLE "));
        Assert.Equal(string.Empty, EmailAddress.Normalize(null));
        Assert.True(EmailAddress.IsValid("jana@klangwerk.example"));
        Assert.False(EmailAddress.IsValid("jana"));
        Assert.False(EmailAddress.IsValid("jana@klangwerk"));
        Assert.False(EmailAddress.IsValid("ja na@klangwerk.example"));
        Assert.False(EmailAddress.IsValid("a@b@klangwerk.example"));
    }
}
