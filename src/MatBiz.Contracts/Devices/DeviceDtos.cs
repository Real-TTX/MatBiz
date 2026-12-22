namespace MatBiz.Contracts.Devices;

/// <summary>The clients of the family that sign in as a device (<c>client</c> of <c>device/start</c>); another name is kept as it came.</summary>
public static class DeviceClients
{
    /// <summary>MatBiz on Windows and macOS (MatBizDesktop).</summary>
    public const string Desktop = "matbiz-desktop";

    /// <summary>MatBiz on the iPhone and the iPad (later, MatBizMobile).</summary>
    public const string Ios = "matbiz-ios";
}

/// <summary>The body of <c>POST device/start</c>.</summary>
/// <param name="Client">Which program asks (<see cref="DeviceClients"/>), at most 40 characters.</param>
/// <param name="DeviceName">The name of the computer or phone (<c>ANNA-PC</c>), at most 120 characters.</param>
/// <param name="Platform">The system (<c>windows</c>, <c>macos</c>, <c>ios</c>), at most 20 characters; optional.</param>
public sealed record DeviceStartInput(string? Client, string? DeviceName, string? Platform = null);

/// <summary>What a device gets when it starts its sign-in (RFC 8628 in short, the shape of MatDo and MatKit).</summary>
/// <param name="DeviceCode">The secret the device polls with; only its hash is kept.</param>
/// <param name="UserCode">The code the person compares in the browser (<c>WXYZ-1234</c>).</param>
/// <param name="VerificationUrl">The page the person opens, with the code.</param>
/// <param name="Interval">Seconds between two polls.</param>
/// <param name="ExpiresIn">Seconds the code is valid.</param>
public sealed record DeviceStartDto(string DeviceCode, string UserCode, string VerificationUrl, int Interval, int ExpiresIn);

/// <summary>The body of <c>POST device/poll</c>.</summary>
/// <param name="DeviceCode">The secret of <see cref="DeviceStartDto.DeviceCode"/>.</param>
public sealed record DevicePollInput(string? DeviceCode);

/// <summary>The answer of <c>POST device/poll</c> once the person allowed the device: the key, given out exactly once.</summary>
/// <param name="Token">The key of the device (<c>mbz_…</c>) for <c>Authorization: Bearer</c>.</param>
/// <param name="AccountName">The name of the person the device works for.</param>
public sealed record DeviceTokenDto(string Token, string AccountName);

/// <summary>What polling a device code gives.</summary>
public enum DevicePollState
{
    /// <summary>Nobody decided yet (<c>428 authorization_pending</c>).</summary>
    Pending = 0,

    /// <summary>Allowed: the key is handed out this once.</summary>
    Token = 1,

    /// <summary>The person denied it (<c>400 access_denied</c>).</summary>
    Denied = 2,

    /// <summary>Expired, unknown, fetched already, or the account is switched off (<c>400 expired_token</c>).</summary>
    Expired = 3,
}

/// <summary>The answer of <c>IDevices.PollAsync</c>.</summary>
/// <param name="State">What was found.</param>
/// <param name="Token">The key, only for <see cref="DevicePollState.Token"/>.</param>
public sealed record DevicePollResult(DevicePollState State, DeviceTokenDto? Token = null);

/// <summary>A sign-in that waits for a person, as the page <c>/Account/Devices/Link</c> shows it.</summary>
/// <param name="UserCode">The code (<c>WXYZ-1234</c>).</param>
/// <param name="Client">The program.</param>
/// <param name="DeviceName">The name of the device.</param>
/// <param name="Platform">The system; empty when the device did not say.</param>
/// <param name="ExpiresAt">Until when the code can be allowed (UTC).</param>
public sealed record DeviceRequestDto(string UserCode, string Client, string DeviceName, string Platform, DateTimeOffset ExpiresAt);

/// <summary>A connected device.</summary>
/// <param name="Id">The id of the device.</param>
/// <param name="Client">The program (<see cref="DeviceClients"/>).</param>
/// <param name="DeviceName">The name of the device.</param>
/// <param name="Platform">The system; empty when the device did not say.</param>
/// <param name="CreatedAt">When it was allowed (UTC).</param>
/// <param name="LastUsedAt">When it last called the API (UTC, at most every five minutes); null for never.</param>
/// <param name="PersonId">The person it works for.</param>
/// <param name="PersonName">The name of that person (for the list of every device, C-10).</param>
public sealed record DeviceDto(
    Guid Id,
    string Client,
    string DeviceName,
    string Platform,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    long PersonId,
    string PersonName);
