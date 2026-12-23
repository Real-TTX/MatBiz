using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Mail;
using MatBiz.Host.Backup;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatUi.Razor;

namespace MatBiz.Host.Connections;

/// <summary>
/// The card "MatCloud" of the page "Verbindungen" (C-04): the state, the account with its address and since when; while MatBiz is connected also whether
/// mails go this way and how many went today, and the last backup there or why it failed (C-05). Everything as it is known, nobody is asked.
/// </summary>
internal sealed class MatCloudCard(ICloudAccount cloud, MailSettingsService mail, CloudBackups backups) : IConnectionCard
{
    public string Id => MatCloudAccount.ConnectionId;

    public int Order => 10;

    public async Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default) => await CardAsync(await cloud.StatusAsync(ct), ct);

    public async Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default) => await CardAsync(await cloud.CheckAsync(ct), ct);

    private async Task<ConnectionCardDto> CardAsync(CloudStatusDto status, CancellationToken ct)
    {
        // a check without an answer: the connection is there, but somebody should look
        var failed = status.State == CloudState.Connected && status.MessageKey is not null;
        var (state, action) = status.State switch
        {
            CloudState.Pending => (ConnectionState.NotConnected, "connections.MatCloud.ShowCode"),
            CloudState.Connected => (failed ? ConnectionState.Problem : ConnectionState.Connected, "connections.Open"),
            CloudState.Lost => (ConnectionState.Problem, "connections.MatCloud.Reconnect"),
            CloudState.SwitchedOff => (ConnectionState.Problem, "connections.Open"),
            _ => (ConnectionState.NotConnected, "connections.MatCloud.Connect"),
        };

        var facts = new List<ConnectionFactDto>();
        if (status.State is CloudState.Connected or CloudState.Lost or CloudState.SwitchedOff && status.Server is { } server)
        {
            var name = status.DisplayName ?? status.Account;
            facts.Add(new ConnectionFactDto("user", name is null ? CloudAddress.Host(server) : $"{name} · {CloudAddress.Host(server)}"));
            if (status.State != CloudState.Lost && status.Since is { } since)
            {
                facts.Add(new ConnectionFactDto("clock", Text.T("connections.MatCloud.SinceAt", UiDates.Stamp(since.UtcDateTime))));
            }
        }

        if (status.State == CloudState.Connected)
        {
            if (Mail(mail.Cloud().Status, cloud.KnownMail) is { } sentence)
            {
                facts.Add(new ConnectionFactDto("mail", sentence));
            }

            var backup = await backups.StateAsync(ct);
            if (backup.Failure is { } why)
            {
                facts.Add(new ConnectionFactDto("archive", Text.T("connections.MatCloud.Backup.FailedShort", why)));
            }
            else if (backup.LastOkAt is { } at)
            {
                facts.Add(new ConnectionFactDto("archive", Text.T("connections.MatCloud.Backup.LastShort", UiDates.Stamp(at), UiHtml.Bytes(backup.LastOkSize))));
            }
        }

        return new ConnectionCardDto(MatCloudAccount.ConnectionId, "connections.MatCloud.Title", "connections.MatCloud.Text", "cloud", state, Text.T(status.StateKey), "/Settings/Connections/MatCloud", action)
        {
            Facts = facts,
            CanCheck = status.State is CloudState.Connected or CloudState.SwitchedOff,
            CheckedAt = status.CheckedAt,
        };
    }

    /// <summary>One sentence about mail: why it waits, that it goes this way (with today's count when it is known), or that the own server goes first; null for nothing.</summary>
    private static string? Mail(MailStatusDto status, CloudMailStatusDto? known) => status switch
    {
        { Way: MailWay.MatCloud, PausedUntil: not null, MessageKey: { } why } => Text.T(why),
        { Way: MailWay.MatCloud } when known is { DailyLimit: > 0 } => Text.T("connections.MatCloud.Mail.CountShort", known.SentToday, known.DailyLimit),
        { Way: MailWay.MatCloud } => Text.T("connections.Mail.MatCloud"),
        { OwnServerFirst: true } => Text.T("connections.Mail.OwnServer"),
        _ => null,
    };
}
