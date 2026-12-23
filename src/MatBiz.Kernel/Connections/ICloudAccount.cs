using MatBiz.Contracts;
using MatBiz.Contracts.Connections;

namespace MatBiz.Kernel.Connections;

/// <summary>
/// The seam to the account of MatCloud the installation is connected with (C-04): one connection for every company. The host fills it (the
/// standalone MatBiz with MatPlatform's <c>MatCloudConnection</c>, later MatCloud itself, X-01), so neither the kernel nor a module knows how.
/// <para>
/// The sign-in and the backups are for administrators of the installation (<c>BizActor.IsAdmin</c>) and stop anybody else with <c>forbidden</c>. The
/// questions about the way and the mails (C-05) ask no right: the mail service has checked its own, a module sends through <c>IMail</c>.
/// </para>
/// <para>
/// A problem is a <see cref="BizException"/> with a code and a text of MatBiz. What the other side writes never comes through, but for one thing: a
/// refused mail or backup says why in MatCloud's own German words, as a quotation in the text (<see cref="CloudErrors"/>), cleaned and cut; never the key.
/// </para>
/// </summary>
public interface ICloudAccount
{
    /// <summary>
    /// Whether the way to MatCloud is open, for services that only want to know that: connected, and not found switched off at the last check.
    /// Asks nobody outside and no right.
    /// </summary>
    bool IsConnected { get; }

    /// <summary>What was heard last about mail (a question, a mail that went out); null for nothing yet. Asks nobody outside and no right.</summary>
    CloudMailStatusDto? KnownMail { get; }

    /// <summary>What was heard last about the backups and the space; null for nothing yet. Asks nobody outside and no right.</summary>
    CloudStorageDto? KnownStorage { get; }

    /// <summary>Where the connection stands, for a service that has to say why the way is closed. Asks nobody outside and no right.</summary>
    Task<CloudState> StateAsync(CancellationToken ct = default);

    /// <summary>Where the connection stands. Asks nobody outside.</summary>
    Task<CloudStatusDto> StatusAsync(CancellationToken ct = default);

    /// <summary>
    /// Starts the sign-in at <paramref name="server"/>: MatCloud answers with a code that an administrator confirms there. The host keeps asking
    /// until it is decided, so nobody has to stay on the page. Already connected or already waiting for a confirmation: nothing happens, what there is
    /// comes back (whoever wants another address calls <see cref="CancelConnectAsync"/> first).
    /// </summary>
    /// <param name="server">The address of the MatCloud with http:// or https://, as the administrator typed it.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>cloud_address</c> (no address), <c>cloud_unreachable</c> (nobody answers), <c>cloud_refused</c> (somebody answers, but not like a MatCloud, or
    /// it refuses), all three at the field <c>Server</c>; <c>cloud_no_data_folder</c>.
    /// </exception>
    Task<CloudStatusDto> StartConnectAsync(string? server, CancellationToken ct = default);

    /// <summary>Asks once now whether the code was confirmed. A question that has begun is not aborted by <paramref name="ct"/>: the key comes only once.</summary>
    /// <exception cref="BizException">
    /// <c>cloud_unreachable</c> (nobody answered), <c>cloud_refused</c> (MatCloud answered with an error); the sign-in goes on waiting.
    /// </exception>
    Task<CloudStatusDto> PollAsync(CancellationToken ct = default);

    /// <summary>Stops waiting for a confirmation; the code is not used.</summary>
    Task<CloudStatusDto> CancelConnectAsync(CancellationToken ct = default);

    /// <summary>
    /// Signs MatBiz out in MatCloud and forgets the key, also when MatCloud does not confirm the sign-out: <see cref="CloudStatusDto.LeftDevice"/> then
    /// names the device somebody has to remove there. Backups in MatCloud stay. Once begun it runs to the end; <paramref name="ct"/> does not stop it.
    /// </summary>
    Task<CloudStatusDto> DisconnectAsync(CancellationToken ct = default);

    /// <summary>
    /// Asks MatCloud whether the connection still holds and keeps the result (<see cref="ConnectionChecks"/>). A bad result is no exception but
    /// the state that comes back (<see cref="CloudState.Lost"/>, <see cref="CloudState.SwitchedOff"/>, <see cref="CloudStatusDto.MessageKey"/>).
    /// </summary>
    Task<CloudStatusDto> CheckAsync(CancellationToken ct = default);

    // ---- mail (C-05)

    /// <summary>
    /// Whether MatCloud sends mail for the account, from which address and how many are left: at most five minutes old, so a run with many mails asks
    /// once. A question nobody answered is not asked again for a minute.
    /// </summary>
    /// <exception cref="BizException">A code of <see cref="CloudErrors"/>.</exception>
    Task<CloudMailStatusDto> MailStatusAsync(CancellationToken ct = default);

    /// <summary>
    /// Sends one mail. Once begun it runs to the end; <paramref name="ct"/> stops it only before. There is no way to ask MatCloud about a mail
    /// afterwards, so an answer that never came is a code of its own.
    /// </summary>
    /// <exception cref="BizException">
    /// <see cref="CloudErrors.MailUnknown"/>: the mail was handed over, no answer came back, it may have gone out; every other code of
    /// <see cref="CloudErrors"/>: it surely did not.
    /// </exception>
    Task SendMailAsync(CloudMailDto mail, CancellationToken ct = default);

    // ---- backups (C-05), only for administrators

    /// <summary>The backups of MatBiz in the account, also the ones of other installations, and the space.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, a code of <see cref="CloudErrors"/>.</exception>
    Task<CloudStorageDto> ListBackupsAsync(CancellationToken ct = default);

    /// <summary>
    /// Uploads <paramref name="content"/> as <paramref name="name"/>. Afterwards MatCloud keeps the newest <paramref name="keep"/> (1 to 10) backups of
    /// this installation, whatever their names; an upload that failed removes nothing.
    /// </summary>
    /// <param name="name">The file name.</param>
    /// <param name="content">The bytes, encrypted by the caller.</param>
    /// <param name="keep">How many backups of this installation stay.</param>
    /// <param name="encrypted">Whether they are encrypted (MatCloud shows it; it never learns the password).</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, a code of <see cref="CloudErrors"/>.</exception>
    Task<CloudBackupDto> UploadBackupAsync(string name, Stream content, int keep, bool encrypted, CancellationToken ct = default);

    /// <summary>Copies the backup <paramref name="id"/> into <paramref name="destination"/>; the caller checks its size and checksum.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, a code of <see cref="CloudErrors"/>.</exception>
    Task DownloadBackupAsync(string id, Stream destination, CancellationToken ct = default);

    /// <summary>Deletes the backup <paramref name="id"/>. MatCloud would delete any backup of the account: the caller deletes only its own.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, a code of <see cref="CloudErrors"/>.</exception>
    Task DeleteBackupAsync(string id, CancellationToken ct = default);
}
