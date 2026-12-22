using MatBiz.Contracts.Notifications;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Notifications;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Notifications;

/// <summary>
/// What the signed-in person wants to be told about (<c>/Notifications/Settings</c>, K-17): the events of the kernel and of the modules that are
/// on and that the person may read, one switch each, by module.
/// </summary>
public sealed class SettingsModel(IBizHost host, INotifications notifications) : UiPageModel
{
    /// <summary>The types that are switched on.</summary>
    [BindProperty]
    public List<string> Types { get; set; } = [];

    public IReadOnlyList<SubscribableEventDto> Events { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (NotificationPages.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        Events = await notifications.SubscribableAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (NotificationPages.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        var saved = await notifications.SetSubscriptionsAsync(Types, ct);
        Flash(saved.Count == 0 ? Text.T("notifications.Settings.SavedNone") : Text.T("notifications.Settings.Saved", saved.Count));
        return Redirect("/Notifications/Settings");
    }
}
