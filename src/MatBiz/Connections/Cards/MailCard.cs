using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatUi.Razor;

namespace MatBiz.Host.Connections.Cards;

/// <summary>
/// The card "Mail" (C-10): connected with a mail server of its own or MatSMTP; mails that go through MatCloud belong to the card of MatCloud, so this one
/// says the way and offers a server. "Prüfen" signs in at the server and sends nothing.
/// </summary>
internal sealed class MailCard(MailSettingsService mail, IMail log, ConnectionChecks checks, IBizHost host) : IConnectionCard
{
    /// <summary>The id of the connection.</summary>
    public const string ConnectionId = "mail";

    /// <summary>How long a mail that did not go out stays on the card.</summary>
    private static readonly TimeSpan FailureShown = TimeSpan.FromHours(24);

    public string Id => ConnectionId;

    public int Order => 30;

    public async Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default)
    {
        // as it is known: IMail.StatusAsync would ask MatCloud
        var status = mail.Cloud().Status;
        var server = mail.CheckedServer();
        var last = server is null ? null : await checks.LastAsync(ConnectionId, ct);
        if (last?.Note != server)
        {
            // the check of another server says nothing about this one
            last = null;
        }

        var own = status.Way is MailWay.Smtp or MailWay.MatSmtp;
        var (state, stateKey) = own
            ? last?.MessageKey is null ? (ConnectionState.Connected, "connections.State.Connected") : (ConnectionState.Problem, "connections.State.CheckFailed")
            : (ConnectionState.NotSetUp, "connections.State.NotSetUp");
        return new ConnectionCardDto(
            ConnectionId, "connections.Mail.Title", "connections.Mail.Text", "mail", state, Text.T(stateKey), "/Settings/Mail", own ? "connections.Open" : "connections.Connect")
        {
            Facts = await FactsAsync(status, ct),
            Hint = last?.MessageKey is { } why ? Text.T(why)
                : status.Way == MailWay.None ? Text.T(status.MessageKey ?? "connections.Mail.None")
                : null,
            CanCheck = server is not null,
            CheckHere = true,
            CheckedAt = last?.At,
        };
    }

    public async Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default)
    {
        var server = mail.CheckedServer();
        var problem = await mail.CheckServerAsync(ct);
        await checks.SaveAsync(ConnectionId, problem is null ? nameof(ConnectionState.Connected) : nameof(ConnectionState.Problem), problem, server, ct);
        return await DescribeAsync(ct);
    }

    private async Task<List<ConnectionFactDto>> FactsAsync(MailStatusDto status, CancellationToken ct)
    {
        var facts = new List<ConnectionFactDto>();
        switch (status.Way)
        {
            case MailWay.Smtp:
                facts.Add(new ConnectionFactDto("server", Text.T("connections.Mail.Own")));
                break;
            case MailWay.MatSmtp:
                facts.Add(new ConnectionFactDto("server", Text.T("connections.Mail.MatSmtp")));
                break;
            case MailWay.MatCloud:
                facts.Add(new ConnectionFactDto("cloud", Text.T("connections.Mail.MatCloud")));
                break;
        }

        if (status.Way == MailWay.MatCloud || status.OwnServerFirst)
        {
            facts.Add(new ConnectionFactDto("info", Text.T("connections.Mail.OwnServer")));
        }

        if (!string.IsNullOrWhiteSpace(status.FromAddress))
        {
            facts.Add(new ConnectionFactDto("mail", Text.T("connections.Mail.Sender", status.FromAddress)));
        }

        if (await LastFailureAsync(ct) is { } at)
        {
            facts.Add(new ConnectionFactDto("alert", Text.T("connections.Mail.LastFailure", UiDates.Short(at.UtcDateTime))));
        }

        return facts;
    }

    /// <summary>When a mail of the actor's company failed for good last, within a day; null for none. Why stands in the log of the mails.</summary>
    private async Task<DateTimeOffset?> LastFailureAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null || !host.Actor.Has(KernelRights.MailRead))
        {
            return null;
        }

        var since = host.Clock.GetUtcNow() - FailureShown;
        var failed = await log.ListAsync(new MailLogQuery(MailDeliveryState.Failed, PageSize: 20), ct);
        return failed.Items.Select(d => d.LastAttemptUtc ?? d.CreatedUtc).Where(at => at >= since).Select(at => (DateTimeOffset?)at).Max();
    }
}
