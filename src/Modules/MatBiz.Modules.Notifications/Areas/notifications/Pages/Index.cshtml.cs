using MatBiz.Modules.Notifications.Data;
using MatBiz.Modules.Notifications.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Notifications.Pages;

/// <summary>The notifications of the signed-in person: unread ones first (a tab for all), open one to go to its record, mark all read.</summary>
[RequirePermission(NotificationsModule.Permissions.Read)]
public sealed class IndexModel(NotificationService notifications, IPlatformContext platform, TimeProvider clock) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public string? Show { get; set; }

    public List<Notification> Items { get; private set; } = [];

    public int Unread { get; private set; }

    public LinkTabsModel Tabs { get; private set; } = null!;

    public DateTime Now => clock.GetUtcNow().UtcDateTime;

    public bool All => Show == "alle";

    public async Task<IActionResult> OnGetAsync()
    {
        if (notifications.Me is null)
        {
            return Forbid();
        }

        Head("Benachrichtigungen", platform.TenantName, ("Benachrichtigungen", null));
        Unread = await notifications.UnreadCountAsync(HttpContext.RequestAborted);
        var query = notifications.Mine();
        if (!All)
        {
            query = query.Where(n => n.ReadDate == null);
        }

        Items = await query.OrderByDescending(n => n.CreateDate).ThenByDescending(n => n.Id).Take(200).ToListAsync(HttpContext.RequestAborted);
        Tabs = new LinkTabsModel("Benachrichtigungen",
        [
            new LinkTab("ungelesen", "Ungelesen", NotificationsModule.Href, "bell", Unread),
            new LinkTab("alle", "Alle", NotificationsModule.Href + "?show=alle", "history"),
        ], All ? "alle" : "ungelesen");
        return Page();
    }

    /// <summary>Opens a notification: marks it read and goes to its record (or back to the list when it points nowhere).</summary>
    public async Task<IActionResult> OnGetOpenAsync(long id)
    {
        var notification = await notifications.ReadAsync(id, HttpContext.RequestAborted);
        return notification?.Href is { } href && Url.IsLocalUrl(href) ? LocalRedirect(href) : Redirect(NotificationsModule.Href);
    }

    public async Task<IActionResult> OnPostReadAllAsync()
    {
        var count = await notifications.ReadAllAsync(HttpContext.RequestAborted);
        Flash(count == 0 ? "Es war schon alles gelesen." : Ui.Plural(count, "Benachrichtigung", "Benachrichtigungen") + " als gelesen markiert.");
        return Redirect(NotificationsModule.Href);
    }
}
