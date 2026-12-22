using MatBiz.Contracts.Accounts;
using MatBiz.Kernel.Data;

namespace MatBiz.Host.Accounts.Models;

/// <summary>
/// A person with an account of this installation (schema <c>host</c>): the e-mail address is the sign-in name. Its <see cref="BizEntity.Id"/> is
/// the <c>PersonId</c> of every other table. Not in the change log (no client syncs accounts); its changes are audited, never the hash.
/// </summary>
internal sealed class Account : BizEntity, ISoftDeletable, INotInChangeLog
{
    public const int NameLength = 200;

    public const int LanguageLength = 8;

    public const int TimeZoneLength = 64;

    public const int ThemeLength = 10;

    /// <summary>The longest subject (and <c>sid</c>) of MatIdentity.</summary>
    public const int IdentitySubjectLength = 200;

    /// <summary>The sign-in name, lower case, unique.</summary>
    public string Email { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The hash of the password (<c>PasswordHasher</c>); null for an account without one (MatIdentity, an invitation).</summary>
    [NoAudit]
    public string? PasswordHash { get; set; }

    public AccountRole Role { get; set; } = AccountRole.User;

    public bool IsActive { get; set; } = true;

    /// <summary>The language of the pages (<c>de</c>, <c>en</c>).</summary>
    public string Language { get; set; } = "de";

    /// <summary>The IANA zone of the person.</summary>
    public string TimeZone { get; set; } = "Europe/Berlin";

    /// <summary><see cref="AccountThemes"/>.</summary>
    public string Theme { get; set; } = AccountThemes.System;

    /// <summary>Wrong passwords or codes in a row.</summary>
    [NoAudit]
    public int FailedSignIns { get; set; }

    /// <summary>Locked until then (UTC).</summary>
    public DateTime? LockoutEndDate { get; set; }

    [NoAudit]
    public DateTime? LastSignInDate { get; set; }

    public DateTime? PasswordChangedDate { get; set; }

    /// <summary>The subject (<c>sub</c>) of MatIdentity the account is linked to (C-02); unique when set, kept also when the account is deleted.</summary>
    public string? IdentitySubject { get; set; }

    /// <summary>When the account was linked to MatIdentity (UTC).</summary>
    public DateTime? IdentityLinkedAt { get; set; }

    /// <summary>Soft delete (kept for later; nothing deletes an account yet).</summary>
    public UpdateState UpdateState { get; set; } = UpdateState.Created;

    public AccountTotp? Totp { get; set; }
}

/// <summary>The second step of an account (RFC 6238). It counts only once <see cref="IsConfirmed"/> is set by a valid first code.</summary>
internal sealed class AccountTotp : BizEntity, INotInChangeLog
{
    public long AccountId { get; set; }

    public Account? Account { get; set; }

    /// <summary>The shared secret, protected with data protection (purpose <c>MatBiz.Accounts.Totp.v1</c>).</summary>
    [NoAudit]
    public string Secret { get; set; } = string.Empty;

    public bool IsConfirmed { get; set; }

    /// <summary>The time step of the last accepted code: a code works once.</summary>
    [NoAudit]
    public long LastUsedStep { get; set; }

    public List<AccountRecoveryCode> RecoveryCodes { get; set; } = [];
}

/// <summary>A recovery code of the second step, kept as its hash only; it works once.</summary>
internal sealed class AccountRecoveryCode : BizEntity, INotAudited, INotInChangeLog
{
    public long AccountTotpId { get; set; }

    public AccountTotp? AccountTotp { get; set; }

    public string CodeHash { get; set; } = string.Empty;

    public DateTime? UsedDate { get; set; }
}

/// <summary>A signed-in browser. The cookie carries only <see cref="Token"/>; the session is valid as long as this row is.</summary>
internal sealed class AccountSession : BizEntity, INotAudited, INotInChangeLog
{
    public const int UserAgentLength = 300;

    public Guid Token { get; set; }

    public long AccountId { get; set; }

    public Account? Account { get; set; }

    public DateTime ExpiresDate { get; set; }

    public DateTime LastSeenDate { get; set; }

    public string? IpAddress { get; set; }

    public string? UserAgent { get; set; }

    public DateTime? RevokedDate { get; set; }

    /// <summary>The claim <c>sid</c> of MatIdentity this session came with (C-02): a back-channel logout that names it ends the session.</summary>
    public string? IdentitySessionId { get; set; }

    /// <summary>
    /// The ID token of MatIdentity (the <c>id_token_hint</c> of the sign-out there), protected with data protection (<c>IdTokenProtector</c>);
    /// never in the clear, never in the audit log (the row is not audited).
    /// </summary>
    [NoAudit]
    public string? IdToken { get; set; }
}

/// <summary>A preference of a person (<c>IPersonPreferences</c>).</summary>
internal sealed class AccountPreference : BizEntity, INotAudited, INotInChangeLog
{
    public const int KeyLength = 80;

    public const int ValueLength = 2000;

    public long AccountId { get; set; }

    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}

/// <summary>The rules of the sign-in of the installation: exactly one row.</summary>
internal sealed class SecurityPolicy : BizEntity, INotInChangeLog
{
    public int SessionDays { get; set; } = SecurityPolicyDto.DefaultSessionDays;

    public SecondStepPolicy RequireTotp { get; set; } = SecondStepPolicy.Off;
}
