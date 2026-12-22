using System.Security.Cryptography;
using System.Text;

namespace MatBiz.Domain.Events;

/// <summary>
/// The signature of a webhook delivery and how a receiver checks it (port of generation 2): the header <c>X-MatBiz-Signature</c> is
/// <c>sha256=HEX(HMAC-SHA256(secret, timestamp + "." + body))</c> in lower case, the timestamp is <c>X-MatBiz-Timestamp</c> (Unix seconds).
/// A receiver also refuses old timestamps.
/// </summary>
public static class WebhookSignature
{
    /// <summary>The prefix of every secret.</summary>
    public const string SecretPrefix = "whsec_";

    /// <summary>The prefix of every signature.</summary>
    public const string SignaturePrefix = "sha256=";

    /// <summary>The signature of <paramref name="body"/> sent at <paramref name="timestamp"/>.</summary>
    public static string Sign(string secret, string timestamp, string body)
    {
        ArgumentNullException.ThrowIfNull(secret);
        ArgumentNullException.ThrowIfNull(timestamp);
        ArgumentNullException.ThrowIfNull(body);
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(timestamp + "." + body));
        return SignaturePrefix + Convert.ToHexStringLower(hash);
    }

    /// <summary>Whether <paramref name="signature"/> is the one of <paramref name="body"/> at <paramref name="timestamp"/> with <paramref name="secret"/> (constant time).</summary>
    public static bool Verify(string secret, string timestamp, string body, string? signature) =>
        signature is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(secret, timestamp, body)), Encoding.ASCII.GetBytes(signature));

    /// <summary>A new secret: <c>whsec_</c> and 32 random bytes, Base64 for addresses without padding.</summary>
    public static string NewSecret() =>
        SecretPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
