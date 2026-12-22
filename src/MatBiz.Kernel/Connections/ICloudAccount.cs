using MatBiz.Contracts;
using MatBiz.Contracts.Connections;

namespace MatBiz.Kernel.Connections;

/// <summary>
/// The seam to the account of MatCloud the installation is connected with (C-04): one connection for every company. The host fills it (the
/// standalone MatBiz with MatPlatform's <c>MatCloudConnection</c>, later MatCloud itself, X-01), so neither the kernel nor a module knows how.
/// <para>
/// Everything but <see cref="IsConnected"/> is for administrators of the installation (<c>BizActor.IsAdmin</c>) and stops anybody else with
/// <c>forbidden</c>. What the other side writes never comes through: a problem is a <see cref="BizException"/> with a code and a text of MatBiz.
/// </para>
/// </summary>
public interface ICloudAccount
{
    /// <summary>
    /// Whether the way to MatCloud is open, for services that only want to know that: connected, and not found switched off at the last check.
    /// Asks nobody outside and no right.
    /// </summary>
    bool IsConnected { get; }

    /// <summary>Where the connection stands. Asks nobody outside.</summary>
    Task<CloudStatusDto> StatusAsync(CancellationToken ct = default);

    /// <summary>
    /// Starts the sign-in at <paramref name="server"/>: MatCloud answers with a code that an administrator confirms there. The host keeps asking
    /// until it is decided, so nobody has to stay on the page. Already connected: nothing happens.
    /// </summary>
    /// <param name="server">The address of the MatCloud with http:// or https://, as the administrator typed it.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>cloud_address</c> (no address), <c>cloud_unreachable</c> (nobody answers), <c>cloud_refused</c> (somebody answers, but not like a MatCloud, or
    /// it refuses), all three at the field <c>Server</c>; <c>cloud_no_data_folder</c>.
    /// </exception>
    Task<CloudStatusDto> StartConnectAsync(string? server, CancellationToken ct = default);

    /// <summary>Asks once now whether the code was confirmed.</summary>
    /// <exception cref="BizException"><c>cloud_refused</c>: MatCloud answered with an error; the sign-in goes on waiting.</exception>
    Task<CloudStatusDto> PollAsync(CancellationToken ct = default);

    /// <summary>Stops waiting for a confirmation; the code is not used.</summary>
    Task<CloudStatusDto> CancelConnectAsync(CancellationToken ct = default);

    /// <summary>Signs MatBiz out in MatCloud (when it can be reached) and forgets the key. Backups in MatCloud stay.</summary>
    Task<CloudStatusDto> DisconnectAsync(CancellationToken ct = default);

    /// <summary>
    /// Asks MatCloud whether the connection still holds and keeps the result (<see cref="ConnectionChecks"/>). A bad result is no exception but
    /// the state that comes back (<see cref="CloudState.Lost"/>, <see cref="CloudState.SwitchedOff"/>, <see cref="CloudStatusDto.MessageKey"/>).
    /// </summary>
    Task<CloudStatusDto> CheckAsync(CancellationToken ct = default);
}
