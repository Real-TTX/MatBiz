using System.Security.Cryptography;
using System.Text;
using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Accounts;

/// <summary>A link that was just made: the key goes into the mail, only its hash into the database.</summary>
/// <param name="Key">The key of the link (32 random bytes, Base64-URL).</param>
/// <param name="Id">The row (<c>account-link:&lt;Id&gt;</c> is the dedup key of its mail).</param>
/// <param name="ExpiresAt">Until when it works (UTC).</param>
internal sealed record IssuedLink(string Key, long Id, DateTime ExpiresAt);

/// <summary>
/// The keys behind the links in mails (K-24, port of MatIdentity's <c>AccountTokenService</c>): made, found by their hash, used once. A new
/// link of a purpose ends the open one of the same purpose.
/// </summary>
internal sealed class AccountLinkService(HostDbContext db, IBizHost host)
{
    /// <summary>How long a link of "Forgot your password?" works.</summary>
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(30);

    /// <summary>How long an invitation works.</summary>
    public static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);

    /// <summary>The longest key that is looked up at all.</summary>
    private const int MaxKeyLength = 100;

    private DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    public static TimeSpan LifetimeOf(AccountLinkPurpose purpose) => purpose == AccountLinkPurpose.Invitation ? InvitationLifetime : ResetLifetime;

    /// <summary>A new key for <paramref name="purpose"/>; the open link of the same purpose stops working. Only its hash is stored.</summary>
    public async Task<IssuedLink> IssueAsync(long accountId, AccountLinkPurpose purpose, string email, CancellationToken ct = default)
    {
        await RevokeAsync(accountId, purpose, ct);
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var link = new AccountLink
        {
            AccountId = accountId,
            Purpose = purpose,
            TokenHash = Hash(key),
            Email = email,
            ExpiresAt = Now.Add(LifetimeOf(purpose)),
        };
        db.AccountLink.Add(link);
        await db.SaveChangesAsync(ct);
        return new IssuedLink(key, link.Id, link.ExpiresAt);
    }

    /// <summary>The link of <paramref name="key"/> (with its account) while it is open, not expired and one of <paramref name="purposes"/>; else null.</summary>
    public async Task<AccountLink?> FindAsync(string? key, IReadOnlyCollection<AccountLinkPurpose> purposes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(purposes);
        if (string.IsNullOrWhiteSpace(key) || key.Length > MaxKeyLength)
        {
            return null;
        }

        var hash = Hash(key.Trim());
        var link = await db.AccountLink.Include(l => l.Account).ThenInclude(a => a!.Totp).FirstOrDefaultAsync(l => l.TokenHash == hash, ct);
        return link is { UsedAt: null, Account: not null } && link.ExpiresAt > Now && purposes.Contains(link.Purpose) ? link : null;
    }

    /// <summary>Marks the link used: it works no more (saved with the next save of the caller).</summary>
    public void Use(AccountLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        link.UsedAt = Now;
    }

    /// <summary>Marks the link used and saves.</summary>
    public async Task UseAsync(AccountLink link, CancellationToken ct = default)
    {
        Use(link);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Ends the open links of an account for <paramref name="purpose"/> (they stay for the count of <see cref="CountSinceAsync"/>).</summary>
    public async Task RevokeAsync(long accountId, AccountLinkPurpose purpose, CancellationToken ct = default)
    {
        var open = await db.AccountLink.Where(l => l.AccountId == accountId && l.Purpose == purpose && l.UsedAt == null).ToListAsync(ct);
        if (open.Count == 0)
        {
            return;
        }

        var now = Now;
        foreach (var link in open)
        {
            link.UsedAt = now;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>How many links of this purpose an account got since <paramref name="since"/> (also used and ended ones): the limit of reset mails.</summary>
    public Task<int> CountSinceAsync(long accountId, AccountLinkPurpose purpose, DateTime since, CancellationToken ct = default) =>
        db.AccountLink.CountAsync(l => l.AccountId == accountId && l.Purpose == purpose && l.CreateDate >= since, ct);

    /// <summary>SHA-256 of a key in lower-case hex (64 characters).</summary>
    public static string Hash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
