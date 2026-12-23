using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatPlatform;

namespace MatBiz.Host.Connections;

/// <summary>
/// <see cref="ICloudAccount"/> of the standalone MatBiz (C-04): MatPlatform's <see cref="MatCloudConnection"/> with the rules of MatBiz around it.
/// Only administrators of the installation; an address is checked before anybody is asked (<see cref="CloudAddress"/>); a problem is told in MatBiz's
/// own words by the status of the answer, never with the words of the other side; "switched off in MatCloud" (403) keeps the key; the last check
/// is kept in the database (<see cref="ConnectionChecks"/>) and the last word about mail and space in <see cref="CloudMemory"/>, so opening a page asks nobody. The key of the device stays where MatPlatform keeps it,
/// protected in the data folder. A cancellation holds while waiting for the turn (<see cref="CloudSignIn.InTurnAsync"/>): asking for the key, keeping it
/// and disconnecting run to the end once begun, whether or not somebody still waits on the page.
/// <para>
/// Mail and backups (C-05, <c>MatCloudAccount.Services.cs</c>): only there the words of MatCloud come through, as a quotation without control characters
/// and without the key, at most <see cref="WordsLength"/> characters.
/// </para>
/// </summary>
internal sealed partial class MatCloudAccount(
    IBizHost host, MatCloudConnection connection, CloudSignIn signIn, CloudMemory memory, ConnectionChecks checks, CloudMailPause pause, IAuditLog audit, IKernelSettings settings) : ICloudAccount
{
    /// <summary>The id of the connection: its card, its last check.</summary>
    public const string ConnectionId = "matcloud";

    /// <summary>The entry of the audit log when the key arrived.</summary>
    public const string ConnectedAction = "connections.matcloud.connected";

    /// <summary>The entry of the audit log when an administrator ended the connection.</summary>
    public const string DisconnectedAction = "connections.matcloud.disconnected";

    /// <summary>A check nobody answered.</summary>
    private const string Unreachable = "Unreachable";

    /// <summary>A check answered with something else than the account.</summary>
    private const string Refused = "Refused";

    /// <summary>The field of the form the problems of an address belong to.</summary>
    private const string ServerField = "Server";

    public bool IsConnected => connection.IsConnected && checks.Last(ConnectionId)?.State != nameof(CloudState.SwitchedOff);

    public async Task<CloudStatusDto> StatusAsync(CancellationToken ct = default)
    {
        DemandAdministrator();
        return await DescribeAsync(await signIn.StatusAsync(ct), ct);
    }

    public async Task<CloudStatusDto> StartConnectAsync(string? server, CancellationToken ct = default)
    {
        DemandAdministrator();
        if (!connection.Enabled)
        {
            throw new BizException("cloud_no_data_folder", "connections.MatCloud.NoData");
        }

        return await DescribeAsync(await signIn.InTurnAsync(() => StartOnceAsync(server, ct), ct), ct);
    }

    public async Task<CloudStatusDto> PollAsync(CancellationToken ct = default)
    {
        DemandAdministrator();
        var server = (await signIn.StatusAsync(ct)).Server ?? MatCloudOptions.DefaultServer;
        var answer = CloudAnswer.Listen();
        MatCloudStatus now;
        try
        {
            now = await signIn.AskAsync(ct);
        }
        catch (Exception ex) when (FromOutside(ex, ct))
        {
            throw Problem(ex, server, field: null);
        }

        // MatPlatform goes on waiting without a word when nobody answered: "not confirmed yet" would be wrong
        return now.State == MatCloudState.Pending && answer.IsMissing
            ? throw Unreached(server, field: null)
            : await DescribeAsync(now, ct);
    }

    public async Task<CloudStatusDto> CancelConnectAsync(CancellationToken ct = default)
    {
        DemandAdministrator();
        signIn.Stop();
        connection.CancelConnect();
        return await StatusAsync(ct);
    }

    public async Task<CloudStatusDto> DisconnectAsync(CancellationToken ct = default)
    {
        DemandAdministrator();
        var left = await signIn.InTurnAsync(DisconnectOnceAsync, ct);
        return (await StatusAsync(ct)) with { LeftDevice = left };
    }

    public async Task<CloudStatusDto> CheckAsync(CancellationToken ct = default)
    {
        DemandAdministrator();
        if (await connection.IsConnectedAsync(ct))
        {
            var (state, message) = await AskAccountAsync(ct);
            await checks.SaveAsync(ConnectionId, state, message, ct);
            if (state == nameof(CloudState.Connected))
            {
                await RefreshAsync(ct);
            }
        }

        return await StatusAsync(ct);
    }

    /// <summary>
    /// Starts a sign-in, unless MatBiz is connected or one is running: somebody may be confirming its code right now, so nothing typed elsewhere throws it
    /// away. Whoever wants another address cancels first.
    /// </summary>
    private async Task<MatCloudStatus> StartOnceAsync(string? server, CancellationToken ct)
    {
        var now = await signIn.StatusAsync(ct);
        if (now.State is MatCloudState.Connected or MatCloudState.Pending)
        {
            return now;
        }

        var address = CloudAddress.Server(server) ?? throw new BizException("cloud_address", "connections.MatCloud.Address") { Field = ServerField };

        // the name of this device in MatCloud carries the public address, which may have changed since the start
        connection.Options.PublicUrl = settings.Get(KernelSettings.PublicUrl);
        try
        {
            signIn.Stop();
            connection.CancelConnect();
            var start = await connection.ConnectAsync(address, pollInBackground: false, ct);
            if (CloudAddress.Code(start.Code) is null || CloudAddress.Page(start.VerificationUrl) is null)
            {
                connection.CancelConnect();
                throw new BizException("cloud_refused", "connections.MatCloud.NoMatCloud", CloudAddress.Host(address)) { Field = ServerField };
            }
        }
        catch (Exception ex) when (FromOutside(ex, ct))
        {
            throw Problem(ex, address, ServerField);
        }

        now = await connection.GetStatusAsync(CancellationToken.None);
        signIn.Watch(host.Actor, now);
        return now;
    }

    /// <summary>
    /// Ends the connection: the sign-out in MatCloud, the key, the last check, the entry of the audit log. What comes back is the name of the device when
    /// MatCloud did not confirm the sign-out (switched off there, a problem, nobody answered): its key still works there until somebody removes it.
    /// </summary>
    private async Task<string?> DisconnectOnceAsync()
    {
        signIn.Stop();
        connection.CancelConnect();
        var before = await connection.GetStatusAsync(CancellationToken.None);
        if (before.State == MatCloudState.NotConnected)
        {
            return null;
        }

        var answer = CloudAnswer.Listen();
        await connection.DisconnectAsync(CancellationToken.None);
        var left = answer.LeftDevice;
        memory.Forget();
        await checks.ClearAsync(ConnectionId, CancellationToken.None);
        await pause.EndAsync(CancellationToken.None);

        // it stands in the log of the company the administrator works in, which others may read: no account and no address
        await audit.WriteAsync(
            DisconnectedAction,
            summary: Text.In(BizLanguages.Default, left ? "connections.MatCloud.Audit.DisconnectedHere" : "connections.MatCloud.Audit.Disconnected"),
            ct: CancellationToken.None);
        return left ? CloudAddress.Name(before.DeviceName) ?? connection.Options.AppName : null;
    }

    /// <summary>Asks for the account: the state to keep and the text key of what went wrong.</summary>
    private async Task<(string State, string? MessageKey)> AskAccountAsync(CancellationToken ct)
    {
        try
        {
            return ((await connection.CheckAsync(ct)).State.ToString(), null);
        }
        catch (Exception ex) when (FromOutside(ex, ct))
        {
            if (!await connection.IsConnectedAsync(ct))
            {
                return (nameof(CloudState.Lost), null);
            }

            var status = (ex as MatCloudException)?.Status;
            if (status == HttpStatusCode.Forbidden)
            {
                return (nameof(CloudState.SwitchedOff), null);
            }

            // nobody answered, or not like a MatCloud: that says nothing new about an app that was switched off there
            var wasOff = (await checks.LastAsync(ConnectionId, ct))?.State == nameof(CloudState.SwitchedOff);
            var (state, message) = status is null ? (Unreachable, "connections.MatCloud.Check.Unreachable") : (Refused, "connections.MatCloud.Check.Refused");
            return (wasOff ? nameof(CloudState.SwitchedOff) : state, message);
        }
    }

    private async Task<CloudStatusDto> DescribeAsync(MatCloudStatus status, CancellationToken ct)
    {
        // without a connection there is no check: the page opens without a question to the database either
        var check = status.State is MatCloudState.Connected or MatCloudState.Lost ? await checks.LastAsync(ConnectionId, ct) : null;
        var state = StateOf(status, check);
        var message = state switch
        {
            CloudState.NotConnected => EndOfSignIn(status.Message),
            CloudState.Lost => status.Message?.Contains("nicht mehr lesen", StringComparison.Ordinal) == true ? "connections.MatCloud.Lost.Key" : "connections.MatCloud.Lost.Removed",
            CloudState.Connected or CloudState.SwitchedOff => check?.MessageKey,
            _ => null,
        };
        return new CloudStatusDto(state)
        {
            CanConnect = connection.Enabled,
            StateKey = state switch
            {
                CloudState.Pending => "connections.MatCloud.State.Pending",
                CloudState.Connected when check?.State == Unreachable => "connections.MatCloud.State.Unreachable",
                CloudState.Connected when message is not null => "connections.MatCloud.State.CheckFailed",
                CloudState.Connected => "connections.State.Connected",
                CloudState.Lost => "connections.MatCloud.State.Lost",
                CloudState.SwitchedOff => "connections.MatCloud.State.SwitchedOff",
                _ => CloudStatusDto.NotConnectedKey,
            },

            // a sign-in that ended without a connection: "once more" means the same address
            Server = (status.Server ?? (message is null ? null : signIn.Server))?.TrimEnd('/'),
            Account = CloudAddress.Name(status.UserName),
            DisplayName = CloudAddress.Name(status.DisplayName),
            DeviceName = CloudAddress.Name(status.DeviceName),
            Since = status.Since,
            Code = CloudAddress.Code(status.Code),
            VerificationUrl = CloudAddress.Page(status.VerificationUrl),
            ExpiresAt = status.ExpiresAt,
            MessageKey = message,
            CheckedAt = check?.At,
        };
    }

    private static CloudState StateOf(MatCloudStatus status, ConnectionCheckDto? check) => status.State switch
    {
        MatCloudState.Pending => CloudState.Pending,
        MatCloudState.Lost => CloudState.Lost,
        MatCloudState.Connected => check?.State == nameof(CloudState.SwitchedOff) ? CloudState.SwitchedOff : CloudState.Connected,
        _ => CloudState.NotConnected,
    };

    /// <summary>
    /// Why the last sign-in ended without a connection, by a word of MatPlatform's German sentence (it gives no reason of its own, proposal P-19); the
    /// tests hold the sentences.
    /// </summary>
    private static string? EndOfSignIn(string? message) =>
        string.IsNullOrEmpty(message) ? null
        : message.Contains("abgelaufen", StringComparison.Ordinal) ? "connections.MatCloud.Expired"
        : message.Contains("abgelehnt", StringComparison.Ordinal) ? "connections.MatCloud.Denied"
        : "connections.MatCloud.Failed";

    /// <summary>Whether a call failed because of the other side (or the way there), not because the caller gave up or MatBiz has a mistake.</summary>
    private static bool FromOutside(Exception ex, CancellationToken ct) =>
        ex is MatCloudException or HttpRequestException or IOException or JsonException or NotSupportedException or FormatException
        || (ex is OperationCanceledException && !ct.IsCancellationRequested);

    /// <summary>A problem in MatBiz's words, by the status of the answer only.</summary>
    private static BizException Problem(Exception ex, string server, string? field)
    {
        if (ex is not MatCloudException { Status: { } status })
        {
            return Unreached(server, field);
        }

        var key = status switch
        {
            // MatCloud answers a sign-in of an app it does not know or that is switched off there with 400
            HttpStatusCode.BadRequest or HttpStatusCode.Forbidden => "connections.MatCloud.NotAllowed",
            HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError => "connections.MatCloud.Busy",
            _ => "connections.MatCloud.NoMatCloud",
        };
        return new BizException("cloud_refused", key, CloudAddress.Host(server)) { Field = field };
    }

    /// <summary>Nobody answered at <paramref name="server"/>.</summary>
    private static BizException Unreached(string server, string? field) =>
        new("cloud_unreachable", "connections.MatCloud.Unreachable", CloudAddress.Host(server)) { Field = field };

    private void DemandAdministrator()
    {
        if (!host.Actor.IsAdmin)
        {
            throw new BizException(BizActor.ForbiddenCode, "kernel.Error.Forbidden");
        }
    }
}
