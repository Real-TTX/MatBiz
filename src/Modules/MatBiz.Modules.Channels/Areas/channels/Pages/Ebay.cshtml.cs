using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Channels.Pages;

/// <summary>
/// "Mit eBay verbinden": sends the person to eBay's sign-in and takes the answer (eBay comes back to this page with <c>code</c> and <c>state</c>; this
/// address is the Accept URL of the RuName). Shows whether the tenant is connected and until when.
/// </summary>
[RequirePermission(ChannelsModule.Permissions.Write)]
public sealed class EbayModel(EbayConnect connect, IPlatformContext platform) : PageModelBase
{
    public string? Missing => connect.Missing;

    public bool Sandbox => connect.Sandbox;

    public DateTime? ConnectedUntil { get; private set; }

    /// <summary>The address to enter as Accept URL at eBay.</summary>
    public string AcceptUrl => $"{Request.Scheme}://{Request.Host}/channels/Ebay";

    public async Task<IActionResult> OnGetAsync(string? code, string? state, string? error)
    {
        var ct = HttpContext.RequestAborted;
        if (code is not null || error is not null)
        {
            var problem = error is not null ? "Die Anmeldung bei eBay wurde abgebrochen oder abgelehnt." : await connect.CompleteAsync(code, state, ct);
            if (problem is null)
            {
                Flash("Mit eBay verbunden. MatBiz stellt die Artikel jetzt selbst ein und holt die Bestellungen ab.");
            }
            else
            {
                FlashError(problem);
            }

            return Redirect("/channels/Ebay");
        }

        ConnectedUntil = await connect.ConnectedUntilAsync(ct);
        Head("eBay verbinden", platform.TenantName, ("Vertriebskanäle", null), ("Artikel im Vertrieb", "/channels"), ("eBay verbinden", null));
        return Page();
    }

    public IActionResult OnPostConnect() => connect.Missing is null ? Redirect(connect.AuthorizeUrl()) : RedirectToPage();

    public async Task<IActionResult> OnPostDisconnectAsync()
    {
        await connect.DisconnectAsync(HttpContext.RequestAborted);
        Flash("Die Verbindung zu eBay ist getrennt.");
        return Redirect("/channels/Ebay");
    }
}
