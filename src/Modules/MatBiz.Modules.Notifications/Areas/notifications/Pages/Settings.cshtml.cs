using MatBiz.Modules.Notifications.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Notifications.Pages;

/// <summary>What the signed-in person wants to be told about: the kinds of event of the modules they may read, one switch each, by module.</summary>
[RequirePermission(NotificationsModule.Permissions.Read)]
public sealed class SettingsModel(NotificationService notifications) : PageModelBase
{
    [BindProperty]
    public List<string> EventTypes { get; set; } = [];

    public List<SubscribableEvent> Events { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (notifications.Me is null)
        {
            return Forbid();
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (notifications.Me is null)
        {
            return Forbid();
        }

        var saved = await notifications.SetSubscriptionsAsync(EventTypes, HttpContext.RequestAborted);
        Flash(saved.Count == 0 ? "Du hast keine Ereignisse abonniert." : $"Gespeichert: {Ui.Plural(saved.Count, "Ereignis", "Ereignisse")} abonniert.");
        return Redirect("/notifications/Settings");
    }

    private async Task LoadAsync()
    {
        ViewData["ActiveHref"] = NotificationsModule.Href;
        ViewData["Width"] = "narrow";
        Head("Abonnements", "Worüber möchtest du benachrichtigt werden?", ("Benachrichtigungen", NotificationsModule.Href), ("Abonnements", null));
        Events = await notifications.SubscribableAsync(HttpContext.RequestAborted);
    }
}
