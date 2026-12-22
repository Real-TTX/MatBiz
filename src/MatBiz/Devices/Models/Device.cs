using MatBiz.Kernel.Data;

namespace MatBiz.Host.Devices.Models;

/// <summary>Where a sign-in of a device stands.</summary>
internal enum DeviceCodeState
{
    /// <summary>Nobody decided yet.</summary>
    Pending = 0,

    /// <summary>A person allowed it for its own account.</summary>
    Allowed = 1,

    /// <summary>A person denied it.</summary>
    Denied = 2,
}

/// <summary>
/// A sign-in of a device that waits for its person (schema <c>host</c>, K-16): the device polls with its secret device code (only the SHA-256 is
/// kept), the person allows the short <see cref="UserCode"/> in the browser. Belongs to a person once decided, never to a company.
/// </summary>
internal sealed class DeviceCode : BizEntity, INotAudited, INotInChangeLog
{
    public const int UserCodeLength = 9;

    /// <summary>The SHA-256 of the device code (lower case hex), unique.</summary>
    public string DeviceCodeHash { get; set; } = string.Empty;

    /// <summary>The code the person compares: <c>WXYZ-1234</c>.</summary>
    public string UserCode { get; set; } = string.Empty;

    public string Client { get; set; } = string.Empty;

    public string DeviceName { get; set; } = string.Empty;

    public string Platform { get; set; } = string.Empty;

    public DeviceCodeState State { get; set; } = DeviceCodeState.Pending;

    /// <summary>The person who decided; null while nobody did.</summary>
    public long? AccountId { get; set; }

    /// <summary>Until when it can be allowed (UTC).</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>When the device fetched its key (UTC): a code gives out its key once.</summary>
    public DateTime? FetchedAt { get; set; }
}

/// <summary>
/// A connected device (schema <c>host</c>, K-16): the key <c>mbz_…</c> of one program on one computer of one person; only its SHA-256 is kept. One
/// per person, client and device name: a new sign-in on the same computer replaces the old one. Disconnecting removes the row.
/// </summary>
internal sealed class Device : BizEntity, INotInChangeLog
{
    public const int ClientLength = 40;

    public const int NameLength = 120;

    public const int PlatformLength = 20;

    public long AccountId { get; set; }

    public string Client { get; set; } = string.Empty;

    public string DeviceName { get; set; } = string.Empty;

    public string Platform { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the key (lower case hex), unique.</summary>
    [NoAudit]
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>When the key was last used (UTC, written at most every five minutes).</summary>
    [NoAudit]
    public DateTime? LastUsedAt { get; set; }

    [NoAudit]
    public string? LastIpAddress { get; set; }
}
