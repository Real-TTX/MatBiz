namespace MatBiz.Contracts.Connections;

/// <summary>Where the connection of the installation with MatCloud stands (C-04).</summary>
public enum CloudState
{
    /// <summary>Not connected (or never was).</summary>
    NotConnected = 0,

    /// <summary>A code is shown: an administrator confirms it in MatCloud.</summary>
    Pending = 1,

    /// <summary>Connected.</summary>
    Connected = 2,

    /// <summary>MatCloud no longer knows the device (it was removed there): connect again.</summary>
    Lost = 3,

    /// <summary>MatBiz is switched off in MatCloud: the key is kept, checking again is enough once it is on there.</summary>
    SwitchedOff = 4,
}

/// <summary>
/// The connection of the installation with an account of MatCloud, for the page and the card "MatCloud" (C-04). It never carries the key of
/// the device, nor a sentence of the other side: what went wrong is a key of the text catalogue.
/// </summary>
/// <param name="State">Where the connection stands.</param>
public sealed record CloudStatusDto(CloudState State)
{
    /// <summary>The text key of "not connected".</summary>
    public const string NotConnectedKey = "connections.State.NotConnected";

    /// <summary>The text key of the state in a word or two, the same on the card and on the page ("Nicht erreichbar" after a check nobody answered).</summary>
    public string StateKey { get; init; } = NotConnectedKey;

    /// <summary>False when MatBiz has no data folder: it cannot keep a connection.</summary>
    public bool CanConnect { get; init; } = true;

    /// <summary>
    /// The address of the MatCloud, without a slash at the end. Not connected: the one of a sign-in that has just ended without a connection
    /// (<see cref="MessageKey"/> says why), else null.
    /// </summary>
    public string? Server { get; init; }

    /// <summary>The account's name for signing in.</summary>
    public string? Account { get; init; }

    /// <summary>The account's name for people.</summary>
    public string? DisplayName { get; init; }

    /// <summary>The name of this MatBiz among the devices of the account.</summary>
    public string? DeviceName { get; init; }

    /// <summary>Since when it is connected.</summary>
    public DateTimeOffset? Since { get; init; }

    /// <summary>While waiting: the code to confirm in MatCloud.</summary>
    public string? Code { get; init; }

    /// <summary>While waiting: the page of MatCloud that confirms the code (always http or https).</summary>
    public string? VerificationUrl { get; init; }

    /// <summary>While waiting: until when the code is valid.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>The text key of what went wrong last (the code expired, MatCloud did not answer the check); null for nothing.</summary>
    public string? MessageKey { get; init; }

    /// <summary>When the connection was checked last; null for never.</summary>
    public DateTimeOffset? CheckedAt { get; init; }

    /// <summary>
    /// Only as the answer of disconnecting: the name of the device when MatCloud did not confirm the sign-out. The key is forgotten here, but it works
    /// there until somebody removes the device. Null when MatCloud signed it out.
    /// </summary>
    public string? LeftDevice { get; init; }
}
