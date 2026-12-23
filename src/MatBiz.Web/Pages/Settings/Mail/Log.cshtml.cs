using MatBiz.Contracts;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Mail;

/// <summary>
/// The mail log of the company (<c>/Settings/Mail/Log</c>): recipient, subject, way, state and error, filtered by state and searched; one mail
/// opens with <c>?id=…</c>, a failed one with "Erneut senden" (<c>kernel.mail.manage</c>). Without a company 404, without <c>kernel.mail.read</c> 403.
/// </summary>
[RequireRight(KernelRights.MailRead)]
public sealed class LogModel(IBizHost host, IMail mail) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<MailDeliveryDto> Mails { get; private set; } = [];

    /// <summary>The mail that is open; null for the list.</summary>
    public MailDeliveryDto? Open { get; private set; }

    /// <summary>Whether the actor may send a mail again.</summary>
    public bool MayRetry => host.Actor.Has(KernelRights.MailManage);

    /// <summary>The tone of a state's pill.</summary>
    public static string Tone(MailDeliveryState state) => MailPages.Tone(state);

    /// <summary>A size for people (<c>12 KB</c>).</summary>
    public static string Size(long bytes) => bytes < 1024 ? bytes + " B" : bytes < 1024 * 1024 ? (bytes / 1024) + " KB" : (bytes / (1024.0 * 1024)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (MailPages.Refuse(this, host, KernelRights.MailRead) is { } refused)
        {
            return refused;
        }

        if (Id is { } id)
        {
            Open = await mail.GetAsync(id, ct);
            return Open is null ? NotFound() : Page();
        }

        var search = ListQuery.Text(Request, "q");
        var states = Enum.GetNames<MailDeliveryState>();
        var state = ListQuery.Choice(Request, "state", states);
        var page = await mail.ListAsync(new MailLogQuery(state is null ? null : Enum.Parse<MailDeliveryState>(state), search, ListQuery.Page(Request)), ct);
        Mails = page.Items;
        Toolbar = new ToolbarModel
        {
            Id = "mail-log",
            Action = "/Settings/Mail/Log",
            Label = Text.T("mail.Log.Title"),
            Search = search,
            SearchPlaceholder = Text.T("mail.Log.Filter.Search"),
            Noun = Text.T("mail.Log.Noun"),
            NounOne = Text.T("mail.Log.NounOne"),
            Total = page.Total,
            Matching = page.Matching,
            Filters = [new FilterField("state", Text.T("mail.Log.Filter.State"), [.. states.Select(s => new FilterOption(s, Text.T("mail.State." + s)))], state)],
        };
        Pager = new PagerModel { Page = page.Page, PageSize = page.PageSize, Total = page.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }

    public async Task<IActionResult> OnPostRetryAsync(CancellationToken ct)
    {
        if (MailPages.Refuse(this, host, KernelRights.MailManage) is { } refused)
        {
            return refused;
        }

        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            var result = await mail.RetryAsync(id, ct);
            if (result.State == MailDeliveryState.Sent)
            {
                Flash(Text.T("mail.Log.Retried"));
            }
            else if (result.State == MailDeliveryState.Pending)
            {
                Flash(Text.T("mail.Log.RetryWaits", result.Error ?? string.Empty));
            }
            else
            {
                FlashError(Text.T("mail.Log.RetryFailed", result.Error ?? string.Empty));
            }
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect("/Settings/Mail/Log?id=" + id);
    }
}

/// <summary>What the pages of the mail share.</summary>
internal static class MailPages
{
    /// <summary>404 without a company, 403 without <paramref name="right"/>; null when the actor may.</summary>
    public static IActionResult? Refuse(UiPageModel page, IBizHost host, string right)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            return page.NotFound();
        }

        return actor.Has(right) ? null : page.StatusCode(StatusCodes.Status403Forbidden);
    }

    /// <summary>The tone of the pill of a mail's state.</summary>
    public static string Tone(MailDeliveryState state) => state switch
    {
        MailDeliveryState.Sent => "ok",
        MailDeliveryState.Failed => "error",
        _ => "busy",
    };
}
