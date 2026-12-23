using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace MatBiz.Kernel.Documents.Dispatch;

/// <summary>
/// The passwords of the links (V-11, after generation 2's <c>ShareService</c>): how they are stored, the count of wrong ones per link, and the ticket a reader
/// keeps after the right one. The count lives in the memory of the process: MatBiz runs in one.
/// </summary>
internal sealed class ShareLock(IDataProtectionProvider protection, TimeProvider clock)
{
    /// <summary>So many wrong passwords lock a link.</summary>
    public const int MaxWrong = 10;

    /// <summary>How long it takes no password then, not even the right one.</summary>
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);

    /// <summary>How long nobody is asked again after the right one.</summary>
    public static readonly TimeSpan TicketFor = TimeSpan.FromHours(4);

    private const int Iterations = 210_000;

    private const int SaltLength = 16;

    private const int HashLength = 32;

    private readonly ConcurrentDictionary<Guid, Count> _wrong = new();

    private readonly IDataProtector _tickets = protection.CreateProtector("MatBiz.DocumentShare.Ticket.v1");

    // ------------------------------------------------------------------------------------------------------------- the count

    /// <summary>
    /// Takes one try at the link <paramref name="share"/>, counted as wrong until <see cref="Forget"/>: many at the same moment get no more tries than one after the
    /// other.
    /// </summary>
    /// <returns>False while the link is locked.</returns>
    public bool TryEnter(Guid share)
    {
        var now = clock.GetUtcNow();
        var count = _wrong.GetOrAdd(share, _ => new Count());
        lock (count)
        {
            if (count.Until <= now)
            {
                count.Tries = 0;
            }

            if (count.Tries >= MaxWrong)
            {
                return false;
            }

            count.Tries++;
            count.Until = now + LockFor;
            return true;
        }
    }

    /// <summary>The password was right: the wrong ones before it do not count any more.</summary>
    public void Forget(Guid share) => _wrong.TryRemove(share, out _);

    /// <summary>How many minutes the link <paramref name="share"/> takes no password; null when it takes one.</summary>
    public int? LockedMinutes(Guid share)
    {
        if (!_wrong.TryGetValue(share, out var count))
        {
            return null;
        }

        lock (count)
        {
            var left = count.Until - clock.GetUtcNow();
            return count.Tries >= MaxWrong && left > TimeSpan.Zero ? (int)Math.Ceiling(left.TotalMinutes) : null;
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the ticket

    /// <summary>What a reader keeps after the right password: bound to the link and to the password it has now.</summary>
    public string Ticket(Guid share, string passwordHash) =>
        _tickets.Protect(string.Join('|', share.ToString("N"), (clock.GetUtcNow() + TicketFor).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), Mark(passwordHash)));

    /// <summary>Whether <paramref name="ticket"/> opens the link <paramref name="share"/> with the password it has now.</summary>
    public bool Opens(string? ticket, Guid share, string passwordHash)
    {
        if (string.IsNullOrEmpty(ticket) || ticket.Length > 1000)
        {
            return false;
        }

        string[] parts;
        try
        {
            parts = _tickets.Unprotect(ticket).Split('|');
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return false;
        }

        return parts.Length == 3
               && parts[0] == share.ToString("N")
               && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var until)
               && until > clock.GetUtcNow().ToUnixTimeSeconds()
               && parts[2] == Mark(passwordHash);
    }

    private static string Mark(string passwordHash) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)));

    // ------------------------------------------------------------------------------------------------------------- the password

    /// <summary>The password as it is stored: PBKDF2 with a salt of its own.</summary>
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        return string.Join('.', Iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(Derive(password, salt, Iterations)));
    }

    /// <summary>Whether <paramref name="password"/> is the one <paramref name="stored"/> was made of.</summary>
    public static bool Verify(string? password, string stored)
    {
        var parts = stored.Split('.');
        return parts.Length == 3
               && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations)
               && CryptographicOperations.FixedTimeEquals(Derive(password ?? string.Empty, Convert.FromBase64String(parts[1]), iterations), Convert.FromBase64String(parts[2]));
    }

    private static byte[] Derive(string password, byte[] salt, int iterations) => Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashLength);

    private sealed class Count
    {
        public int Tries { get; set; }

        public DateTimeOffset Until { get; set; }
    }
}
