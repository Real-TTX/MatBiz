using MatBiz.Contracts.Notifications;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Notifications;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Notifications;

/// <summary>
/// The notifications of the signed-in person (<c>/Notifications</c>, K-17): unread first, one opens its record and is marked read
/// (<c>?handler=Open</c>), "Alle als gelesen markieren". Every person of a company has it; without a company 404, without a person 403.
/// </summary>
public sealed class IndexModel(IBizHost host, INotifications notifications, IRecordLinks links) : UiPageModel
{
    /// <summary>The notification to open.</summary>
    [BindProperty]
    public Guid? Id { get; set; }

    public IReadOnlyList<NotificationDto> Items { get; private set; } = [];

    public PagerModel Pager { get; private set; } = null!;

    public int Unread { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (NotificationPages.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        var page = await notifications.ListAsync(new NotificationQuery(Page: ListQuery.Page(Request)), ct);
        Items = page.Items;
        Unread = await notifications.UnreadCountAsync(ct);
        Pager = new PagerModel { Page = page.Page, PageSize = page.PageSize, Total = page.Matching, Url = p => "/Notifications?page=" + p };
        return Page();
    }

    /// <summary>Marks the notification read and goes to the page of its record (K-13's links), or back to the list when it points nowhere.</summary>
    public async Task<IActionResult> OnPostOpenAsync(CancellationToken ct)
    {
        if (NotificationPages.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        if (Id is not { } id || await notifications.ReadAsync(id, ct) is not { } notification)
        {
            return NotFound();
        }

        return NotificationPages.HrefOf(notification, links) is { } href && Url.IsLocalUrl(href) ? LocalRedirect(href) : Redirect(NotificationPages.Href);
    }

    public async Task<IActionResult> OnPostReadAllAsync(CancellationToken ct)
    {
        if (NotificationPages.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        var count = await notifications.ReadAllAsync(ct);
        Flash(count == 0 ? Text.T("notifications.AllRead.None") : Text.T("notifications.AllRead.Done", count));
        return Redirect(NotificationPages.Href);
    }
}

/// <summary>What the pages of the notifications share.</summary>
internal static class NotificationPages
{
    /// <summary>The address of the list.</summary>
    public const string Href = "/Notifications";

    /// <summary>404 without a company, 403 without a person (a key of another program has no notifications); null when the actor may.</summary>
    public static IActionResult? Refuse(UiPageModel page, IBizHost host)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            return page.NotFound();
        }

        return actor.PersonId is null ? page.StatusCode(StatusCodes.Status403Forbidden) : null;
    }

    /// <summary>Where a notification leads: the page of its record (K-13); null when it is about no record or the module of the record is off.</summary>
    public static string? HrefOf(NotificationDto notification, IRecordLinks links) =>
        notification.Record is { } record ? links.HrefOf(record) : null;
}
