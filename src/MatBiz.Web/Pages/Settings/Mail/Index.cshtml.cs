using MatBiz.Contracts;
using MatBiz.Contracts.Mail;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatBiz.Contracts.Rights;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Mail;

/// <summary>
/// The page "E-Mail" (<c>/Settings/Mail</c>): one sentence on the way mails go now, the server of the installation (administrators; fixed while
/// MatSMTP of the platform decides), the sender of the company (<c>kernel.mail.manage</c>) and "Testmail senden". Who may neither 403.
/// </summary>
[RequireRight(KernelRights.MailManage)]
public sealed class IndexModel(MailSettingsService settings, IMail mail) : UiPageModel
{
    // ---------------------------------------------------------------- server

    [BindProperty]
    public MailRoute Route { get; set; }

    [BindProperty]
    public string? Host { get; set; }

    [BindProperty]
    public int? Port { get; set; }

    [BindProperty]
    public MailSecurity Security { get; set; }

    [BindProperty]
    public string? UserName { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public bool ClearPassword { get; set; }

    [BindProperty]
    public string? FromAddress { get; set; }

    [BindProperty]
    public long? ServerRevision { get; set; }

    // ---------------------------------------------------------------- company

    [BindProperty]
    public string? FromName { get; set; }

    [BindProperty]
    public string? ReplyTo { get; set; }

    [BindProperty]
    public string? Bcc { get; set; }

    [BindProperty]
    public string? Signature { get; set; }

    [BindProperty]
    public long? CompanyRevision { get; set; }

    // ---------------------------------------------------------------- test

    [BindProperty]
    public string? TestTo { get; set; }

    /// <summary>What the page shows.</summary>
    public MailSettingsDto View { get; private set; } = null!;

    /// <summary>The reason the test mail failed, right after it; null otherwise.</summary>
    public string? TestError { get; private set; }

    /// <summary>The routes to choose from.</summary>
    public IReadOnlyList<Choice> Routes => [.. View.Routes.Select(r => new Choice(r.ToString(), Text.T("mail.Route." + r)))];

    /// <summary>The kinds of encryption to choose from.</summary>
    public static IReadOnlyList<Choice> Securities => [.. Enum.GetValues<MailSecurity>().Select(s => new Choice(s.ToString(), Text.T("mail.Security." + s)))];

    /// <summary>The sentence on the way mails go now.</summary>
    public string WaySentence => View.Status switch
    {
        { Way: MailWay.MatCloud, PausedUntil: { } until, MessageKey: { } why } => Text.T("mail.Way.Paused", Text.T(why), UiDates.Stamp(until.UtcDateTime)),
        { Way: MailWay.None, MessageKey: { } closed } => Text.T(closed),
        { Way: MailWay.Smtp, OwnServerFirst: true } => Text.T("mail.Way.Smtp.First", View.Status.FromAddress ?? string.Empty),
        { Way: MailWay.MatCloud, FromAddress: { } sender } => Text.T("mail.Way.MatCloud.As", sender),
        _ => WayText(View.Status.Way),
    };

    private string WayText(MailWay way) => way switch
    {
        MailWay.MatSmtp => Text.T("mail.Way.MatSmtp", View.PlatformHost ?? string.Empty, View.Status.FromAddress ?? MailService.FallbackFrom),
        MailWay.Smtp => Text.T("mail.Way.Smtp", View.Status.FromAddress ?? string.Empty),
        MailWay.MatCloud => Text.T("mail.Way.MatCloud"),
        _ => Text.T("mail.Way.None"),
    };

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!settings.MayOpen)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        await LoadAsync(fill: true, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostServerAsync(CancellationToken ct)
    {
        if (!settings.MayServer)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            await settings.SaveServerAsync(new MailServerInput(Route, Host, Port, Security, UserName, Password, ClearPassword, FromAddress, ServerRevision), ct);
        }
        catch (BizConflictException ex)
        {
            AddError(null, Text.T(ex.TextKey));
            await LoadAsync(fill: false, ct);
            return Page();
        }
        catch (BizException ex)
        {
            AddError(FieldOf(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(fill: false, ct);
            return Page();
        }

        Flash(Text.T("mail.Server.Saved"));
        return Redirect("/Settings/Mail");
    }

    public async Task<IActionResult> OnPostCompanyAsync(CancellationToken ct)
    {
        if (!settings.MayCompany)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            await settings.SaveCompanyAsync(new MailCompanyInput(FromName, ReplyTo, Bcc, Signature, CompanyRevision), ct);
        }
        catch (BizConflictException ex)
        {
            AddError(null, Text.T(ex.TextKey));
            await LoadAsync(fill: false, ct);
            return Page();
        }
        catch (BizException ex)
        {
            AddError(FieldOf(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(fill: false, ct);
            return Page();
        }

        Flash(Text.T("mail.Company.Saved"));
        return Redirect("/Settings/Mail");
    }

    public async Task<IActionResult> OnPostTestAsync(CancellationToken ct)
    {
        if (!settings.MayCompany)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        string? error;
        try
        {
            error = await mail.SendTestAsync(TestTo ?? string.Empty, ct);
        }
        catch (BizException ex)
        {
            ModelState.Clear();
            AddError(nameof(TestTo), Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(fill: true, ct);
            return Page();
        }

        if (error is null)
        {
            Flash(Text.T("mail.Test.Sent", TestTo!.Trim()));
            return Redirect("/Settings/Mail");
        }

        // the reason stays on the page beside the form, the mail is in the log
        ModelState.Clear();
        await LoadAsync(fill: true, ct);
        TestError = Text.T("mail.Test.Failed", error);
        return Page();
    }

    private async Task LoadAsync(bool fill, CancellationToken ct)
    {
        View = await settings.GetAsync(ct);
        if (!fill)
        {
            ServerRevision = View.Server?.Revision;
            CompanyRevision = View.Company?.Revision;
            return;
        }

        if (View.Server is { } server)
        {
            Route = server.Route;
            Host = server.Host;
            Port = server.Port;
            Security = server.Security;
            UserName = server.UserName;
            FromAddress = server.FromAddress;
            ServerRevision = server.Revision;
        }

        if (View.Company is { } company)
        {
            FromName = company.FromName;
            ReplyTo = company.ReplyTo;
            Bcc = company.Bcc;
            Signature = company.Signature;
            CompanyRevision = company.Revision;
        }
    }

    /// <summary>The field of the form a setting's key names.</summary>
    private static string? FieldOf(string? key) => key switch
    {
        MailSettings.Route => nameof(Route),
        MailSettings.Host => nameof(Host),
        MailSettings.Port => nameof(Port),
        MailSettings.Security => nameof(Security),
        MailSettings.UserName => nameof(UserName),
        MailSettings.Password => nameof(Password),
        MailSettings.FromAddress => nameof(FromAddress),
        MailSettings.FromName => nameof(FromName),
        MailSettings.ReplyTo => nameof(ReplyTo),
        MailSettings.Bcc => nameof(Bcc),
        MailSettings.Signature => nameof(Signature),
        _ => key,
    };
}
