using MatBiz.Domain.Events;

namespace MatBiz.Domain.Tests.Events;

public sealed class WebhookSignatureTests
{
    [Fact]
    public void A_webhook_signature_verifies_only_its_body_and_secret()
    {
        var secret = WebhookSignature.NewSecret();
        var sig = WebhookSignature.Sign(secret, "1700000000", "{\"a\":1}");

        Assert.True(WebhookSignature.Verify(secret, "1700000000", "{\"a\":1}", sig));
        Assert.False(WebhookSignature.Verify(secret, "1700000000", "{\"a\":2}", sig));
        Assert.False(WebhookSignature.Verify(secret, "1700000001", "{\"a\":1}", sig));
        Assert.False(WebhookSignature.Verify(WebhookSignature.NewSecret(), "1700000000", "{\"a\":1}", sig));
        Assert.False(WebhookSignature.Verify(secret, "1700000000", "{\"a\":1}", null));
    }

    [Fact]
    public void The_signature_is_the_lower_case_hmac_of_timestamp_dot_body()
    {
        // HMAC-SHA256("key", "1.{}"), computed independently
        var expected = "sha256=" + Convert.ToHexStringLower(
            System.Security.Cryptography.HMACSHA256.HashData("key"u8.ToArray(), "1.{}"u8.ToArray()));
        Assert.Equal(expected, WebhookSignature.Sign("key", "1", "{}"));
        Assert.Matches("^sha256=[0-9a-f]{64}$", WebhookSignature.Sign("key", "1", "{}"));
    }

    [Fact]
    public void A_new_secret_is_random_and_fits_an_address()
    {
        var one = WebhookSignature.NewSecret();
        var two = WebhookSignature.NewSecret();
        Assert.NotEqual(one, two);
        Assert.Matches("^whsec_[A-Za-z0-9_-]{43}$", one);
    }
}
