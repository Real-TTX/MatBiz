using MatBiz.Sdk.Data;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;

namespace MatBiz.Web.Data.Entities;

/// <summary>A person with a local account. The role is global (Admin or User); which tenants the person works in says <see cref="TenantMember"/>.</summary>
public class User : AuditedEntity, ISoftDeletable
{
    /// <summary>The sign-in name (lower case). It does not have to be a working mailbox.</summary>
    public string Email { get; set; } = "";

    public string DisplayName { get; set; } = "";

    [NoAudit]
    public string? PasswordHash { get; set; }

    public PlatformRole Role { get; set; } = PlatformRole.User;

    public bool IsActive { get; set; } = true;

    /// <summary>"system", "light" or "dark": kept per user, applied at sign-in.</summary>
    public string Theme { get; set; } = "system";

    /// <summary>The subject of MatIdentity when the account is linked to it (sign-in through MatIdentity, optional).</summary>
    public string? ExternalSubject { get; set; }

    /// <summary>The tenant a new session starts in.</summary>
    public long? DefaultTenantId { get; set; }

    public DateTime? LastLoginDate { get; set; }

    public int FailedLogins { get; set; }

    public DateTime? LockoutEndDate { get; set; }

    public DateTime? PasswordChangedDate { get; set; }

    public UpdateState UpdateState { get; set; } = UpdateState.Created;

    public UserTotp? Totp { get; set; }

    public List<TenantMember> Memberships { get; set; } = [];

    public string Initials => Fmt.Initials(DisplayName);
}

/// <summary>The second factor of a user (RFC 6238). It counts only once <see cref="IsConfirmed"/> is set by a valid first code.</summary>
public class UserTotp : AuditedEntity
{
    public long UserId { get; set; }

    public User? User { get; set; }

    /// <summary>The shared secret, protected with the key ring of the application.</summary>
    [NoAudit]
    public string Secret { get; set; } = "";

    public bool IsConfirmed { get; set; }

    /// <summary>The time step of the last accepted code: a code works once.</summary>
    [NoAudit]
    public long LastUsedStep { get; set; }

    public List<UserRecoveryCode> RecoveryCodes { get; set; } = [];
}

public class UserRecoveryCode : AuditedEntity, INotAudited
{
    public long UserTotpId { get; set; }

    public UserTotp? UserTotp { get; set; }

    public string CodeHash { get; set; } = "";

    public DateTime? UsedDate { get; set; }
}

/// <summary>A signed-in browser. The cookie carries only <see cref="Token"/>; the session is valid as long as this row is.</summary>
public class UserSession : AuditedEntity, INotAudited
{
    public Guid Token { get; set; } = Guid.NewGuid();

    public long UserId { get; set; }

    public User? User { get; set; }

    /// <summary>The tenant the person works in with this browser; changed by the tenant switcher.</summary>
    public long? ActiveTenantId { get; set; }

    public DateTime ExpiresDate { get; set; }

    public DateTime LastSeenDate { get; set; }

    public string? IpAddress { get; set; }

    public string? UserAgent { get; set; }

    /// <summary>The ID token of MatIdentity, for the sign-out there.</summary>
    public string? IdToken { get; set; }

    public DateTime? RevokedDate { get; set; }
}

/// <summary>An organisation that works in MatBiz with data of its own. Every business record belongs to exactly one tenant.</summary>
public class Tenant : AuditedEntity, ISoftDeletable
{
    public string Name { get; set; } = "";

    /// <summary>A short, unique name for addresses and exports (<c>acme</c>).</summary>
    public string Slug { get; set; } = "";

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public UpdateState UpdateState { get; set; } = UpdateState.Created;

    public List<TenantMember> Members { get; set; } = [];
}

/// <summary>A person may work in a tenant. Administrators may work in every tenant without a membership.</summary>
public class TenantMember : AuditedEntity
{
    public long TenantId { get; set; }

    public Tenant? Tenant { get; set; }

    public long UserId { get; set; }

    public User? User { get; set; }
}
