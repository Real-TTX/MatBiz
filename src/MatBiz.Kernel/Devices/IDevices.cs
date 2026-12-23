using MatBiz.Contracts.Devices;
using MatBiz.Contracts.Lists;

namespace MatBiz.Kernel.Devices;

/// <summary>
/// The devices of the client API (K-16, ARCHITECTURE 5.4): a device signs in in the browser and gets a key <c>mbz_…</c> of its own, with the rights
/// of its person. <b>Every person allows and disconnects devices for its own account</b>; an administrator of the installation disconnects any
/// (<see cref="RevokeAnyAsync"/>). Only the SHA-256 of the key and of the device code is stored. The standalone MatBiz implements it in its host
/// (schema <c>host</c>); MatPlatform 3.0 may replace it with <c>MatDeviceSignIn</c>.
/// </summary>
public interface IDevices
{
    /// <summary>Starts the sign-in of a device; <paramref name="baseUrl"/> is the address of MatBiz the person opens. Removes codes that expired a day ago.</summary>
    Task<DeviceStartDto> StartAsync(string? client, string? deviceName, string? platform, string baseUrl, CancellationToken ct = default);

    /// <summary>
    /// The device asks whether its person decided. Allowed: the key is made and given out this once (a device of the same person, client and
    /// name is replaced); a second poll at the same time finds the code fetched.
    /// </summary>
    Task<DevicePollResult> PollAsync(string? deviceCode, CancellationToken ct = default);

    /// <summary>A sign-in that waits (case and dash of the code do not matter); null when there is none or it expired.</summary>
    Task<DeviceRequestDto?> FindAsync(string? userCode, CancellationToken ct = default);

    /// <summary>The person of the actor allows or denies the device for its own account; null when the code waits for nobody any more.</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c> (nobody).</exception>
    Task<DeviceRequestDto?> DecideAsync(string? userCode, bool allow, CancellationToken ct = default);

    /// <summary>The devices of the actor's person, the newest first.</summary>
    Task<IReadOnlyList<DeviceDto>> ListMineAsync(CancellationToken ct = default);

    /// <summary>Every device of the installation (only an administrator).</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>.</exception>
    Task<IReadOnlyList<DeviceDto>> ListAllAsync(CancellationToken ct = default);

    /// <summary>What the list of every device offers: search, sorts, columns (C-10, the page <c>/Settings/Connections/Devices</c>).</summary>
    ListDefinitionDto ListDefinition();

    /// <summary>A page of every device of the installation, the one used last first (only an administrator; C-10: the list and the card "Geräte").</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>.</exception>
    Task<PageResult<DeviceDto>> ListAsync(ListRequest request, CancellationToken ct = default);

    /// <summary>Disconnects a device of the actor's person: its key stops working at once. Answers it; null when it is not one of the person's.</summary>
    Task<DeviceDto?> RevokeAsync(Guid deviceId, CancellationToken ct = default);

    /// <summary>Disconnects any device (only an administrator), with the audit entry <c>connections.device.revoked</c>; null when there is none.</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>.</exception>
    Task<DeviceDto?> RevokeAnyAsync(Guid deviceId, CancellationToken ct = default);

    /// <summary>The device of the current call (a key <c>mbz_…</c>); null for a browser, a key of another program or the system.</summary>
    DeviceDto? Current { get; }
}
