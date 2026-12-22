using System.Security.Cryptography;

namespace MatBiz.Host.Accounts.Security;

/// <summary>
/// PBKDF2-SHA512 with a random salt (port of generation 2). The stored text names the algorithm and the cost
/// (<c>v1.&lt;rounds&gt;.&lt;salt&gt;.&lt;key&gt;</c>), so the cost can be raised later: <see cref="NeedsRehash"/> says when a hash is older.
/// </summary>
internal static class PasswordHasher
{
    /// <summary>The rounds of a new hash.</summary>
    public const int Iterations = 210_000;

    private const int SaltSize = 16;
    private const int KeySize = 32;

    /// <summary>A new hash of <paramref name="password"/> with today's cost.</summary>
    public static string Hash(string password) => Hash(password, Iterations);

    /// <summary>A hash with a cost of its own (tests of <see cref="NeedsRehash"/>).</summary>
    internal static string Hash(string password, int iterations)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA512, KeySize);
        return $"v1.{iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(key)}";
    }

    /// <summary>Whether <paramref name="password"/> is the one of <paramref name="stored"/>; false for no hash and for a hash it cannot read.</summary>
    public static bool Verify(string password, string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return false;
        }

        var parts = stored.Split('.');
        if (parts.Length != 4 || parts[0] != "v1" || !int.TryParse(parts[1], out var iterations) || iterations <= 0)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password ?? string.Empty, salt, iterations, HashAlgorithmName.SHA512, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>True when the hash was made with a lower cost than today's: the caller stores a new one after a successful sign-in.</summary>
    public static bool NeedsRehash(string stored) =>
        !(stored.Split('.') is ["v1", var rounds, _, _] && int.TryParse(rounds, out var n) && n >= Iterations);

    /// <summary>A hash for one-time secrets that are looked up by their hash only (recovery codes): fast and salted by the context.</summary>
    public static string HashToken(string value, string context) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(context + "\0" + value.Trim().ToUpperInvariant())));

    /// <summary>A random code from letters and digits that cannot be mixed up (no 0/O, 1/I), for recovery codes.</summary>
    public static string RandomCode(int length)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return new string(chars);
    }
}
