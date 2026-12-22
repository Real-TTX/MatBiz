using MatBiz.Kernel.Data;

namespace MatBiz.Host.Accounts.Models;

/// <summary>What a link in a mail is for (K-24).</summary>
internal enum AccountLinkPurpose
{
    /// <summary>"Forgot your password?": a new password (30 minutes).</summary>
    PasswordReset = 1,

    /// <summary>An administrator made the account: the person chooses the password (7 days).</summary>
    Invitation = 2,
}

/// <summary>
/// The key behind a link in a mail (port of MatIdentity's <c>AccountToken</c>). Only the SHA-256 hash of the key is stored (who reads the database
/// cannot use a link); it works once and only until <see cref="ExpiresAt"/>; a new one of the same purpose ends the old one. Ended links stay (with
/// <see cref="UsedAt"/>), so the limit of reset mails counts them.
/// </summary>
internal sealed class AccountLink : BizEntity, INotInChangeLog
{
    /// <summary>The length of <see cref="TokenHash"/> (SHA-256 in hex).</summary>
    public const int HashLength = 64;

    public long AccountId { get; set; }

    public Account? Account { get; set; }

    public AccountLinkPurpose Purpose { get; set; }

    /// <summary>SHA-256 of the key, lower-case hex.</summary>
    [NoAudit]
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>The address the mail went to: the link works only while the account still has it.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Until when the link works (UTC).</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>When the link was used or ended (a newer link, a new password, a mail that could not be queued); null while it is open.</summary>
    public DateTime? UsedAt { get; set; }
}
