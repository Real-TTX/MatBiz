using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Mail;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Connections;

/// <summary>
/// The page "MatCloud" (<c>/Settings/Connections/MatCloud</c>, C-04): connect with an account (an address, then a code that is confirmed in MatCloud),
/// check, connect again, disconnect; while connected also the switch for mails through MatCloud (C-05) and, drawn by the host, the backups. It knows only
/// <see cref="ICloudAccount"/>; opening it asks nobody outside.
/// </summary>
public sealed class MatCloudModel(IBizHost host, ICloudAccount cloud, MailSettingsService settings) : ConnectionPageModel(host)
{
    /// <summary>The address of the page.</summary>
    public const string Address = "/Settings/Connections/MatCloud";

    /// <summary>The address the field "Server" suggests.</summary>
    public const string DefaultServer = "https://matcloud.info";

    [BindProperty]
    public string? Server { get; set; }

    /// <summary>Whether mails go through MatCloud, as posted.</summary>
    [BindProperty]
    public bool UseCloud { get; set; }

    public CloudStatusDto Status { get; private set; } = new(CloudState.NotConnected);

    /// <summary>The switch and the way of the mails; null without a connection: then there is nothing to switch.</summary>
    public MailCloudDto? Mail => Status.State == CloudState.Connected ? settings.Cloud() : null;

    /// <summary>"Heute 14 von 200", or what brings the number.</summary>
    public string MailCount => cloud.KnownMail is { } known
        ? Text.T("connections.MatCloud.Mail.Count", known.SentToday, known.DailyLimit)
        : Text.T("connections.MatCloud.Mail.CountUnknown");

    /// <summary>Which way the mails go, when that is not what the switch says, or why they wait; null for nothing to say.</summary>
    public string? MailSentence => Mail switch
    {
        null or { UseCloud: false } => null,
        { Status: { PausedUntil: { } until, MessageKey: { } why } } => Text.T("mail.Way.Paused", Text.T(why), UiDates.Stamp(until.UtcDateTime)),
        { Status.OwnServerFirst: true } => Text.T("connections.Mail.OwnServer"),
        { Status.Way: MailWay.MatSmtp } => Text.T("connections.Mail.MatSmtp"),
        { Status.Way: MailWay.MatCloud } => null,
        _ => cloud.KnownMail switch
        {
            { Available: false, Note: { } note } => Text.T("connections.MatCloud.Says.MailUnavailable", note),
            { Available: false } => Text.T("mail.Cloud.NoMail"),
            _ => null,
        },
    };

    /// <summary>A sentence about what the person has just pressed, without a redirect ("not confirmed yet"); null for none.</summary>
    public string? Notice { get; private set; }

    /// <summary>The device MatCloud did not sign out when MatBiz was disconnected: the page says once that somebody has to remove it there.</summary>
    [TempData]
    public string? LeftDevice { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Status = await cloud.StatusAsync(ct);
        Server = Status.Server ?? DefaultServer;
    }

    /// <summary>
    /// Where the sign-in stands, for the script that waits for the confirmation (<c>cloud-link.js</c>): the state and the code that is valid now, which
    /// is another one when somebody started again elsewhere.
    /// </summary>
    public async Task<IActionResult> OnGetStateAsync(CancellationToken ct)
    {
        var status = await cloud.StatusAsync(ct);
        return new JsonResult(new { state = status.State.ToString(), code = status.Code });
    }

    /// <summary>"Mit MatCloud verbinden" and "Neu verbinden".</summary>
    public async Task<IActionResult> OnPostConnectAsync(CancellationToken ct)
    {
        try
        {
            await cloud.StartConnectAsync(Server, ct);
            return Redirect(Address);
        }
        catch (BizException ex)
        {
            Status = await cloud.StatusAsync(ct);

            // the field is on the page only while there is no connection; "Neu verbinden" has none, its problem stands above
            AddError(Status.State == CloudState.NotConnected ? ex.Field : null, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }
    }

    /// <summary>"Jetzt prüfen" while waiting.</summary>
    public async Task<IActionResult> OnPostPollAsync(CancellationToken ct)
    {
        try
        {
            Status = await cloud.PollAsync(ct);
            if (Status.State != CloudState.Pending)
            {
                return Redirect(Address);
            }

            Notice = Text.T("connections.MatCloud.StillPending");
        }
        catch (BizException ex)
        {
            Status = await cloud.StatusAsync(ct);
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Page();
    }

    /// <summary>"Abbrechen" while waiting.</summary>
    public async Task<IActionResult> OnPostCancelAsync(CancellationToken ct)
    {
        await cloud.CancelConnectAsync(ct);
        return Redirect(Address);
    }

    /// <summary>"Prüfen": what came out is on the page afterwards.</summary>
    public async Task<IActionResult> OnPostCheckAsync(CancellationToken ct)
    {
        var status = await cloud.CheckAsync(ct);
        if (status is { State: CloudState.Connected, MessageKey: null })
        {
            Flash(Text.T("connections.MatCloud.CheckedOk"));
        }

        return Redirect(Address);
    }

    /// <summary>The switch for mails through MatCloud.</summary>
    public async Task<IActionResult> OnPostMailAsync(CancellationToken ct)
    {
        await settings.SaveUseCloudAsync(UseCloud, ct);
        Flash(Text.T(UseCloud ? "connections.MatCloud.Mail.On" : "connections.MatCloud.Mail.Off"));
        return Redirect(Address);
    }

    /// <summary>"Trennen", after the question.</summary>
    public async Task<IActionResult> OnPostDisconnectAsync(CancellationToken ct)
    {
        // a warning about the device stays on the page, a toast would be gone before its name is read
        LeftDevice = (await cloud.DisconnectAsync(ct)).LeftDevice;
        if (LeftDevice is null)
        {
            Flash(Text.T("connections.MatCloud.Disconnected"));
        }

        return Redirect(Address);
    }
}
