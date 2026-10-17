using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Services.Auth;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Account;

/// <summary>The tenant switcher of the menu posts here: the session works in the chosen tenant from now on (and the next sign-in starts there).</summary>
public sealed class SwitchModel(SignInService signIn, IAuditLog audit) : PageModelBase
{
    public IActionResult OnGet() => RedirectToPage("/Index");

    public async Task<IActionResult> OnPostAsync(long tenantId, string? returnUrl)
    {
        if (!await signIn.SwitchTenantAsync(HttpContext, tenantId))
        {
            FlashError("Auf diesen Mandanten hast du keinen Zugriff.");
            return LocalRedirect("/");
        }

        await audit.WriteAsync("tenant.switched", "Tenant", tenantId);
        Flash("Mandant gewechselt.");

        // A page of a record of the old tenant would answer 404 in the new one: the list or the start is the better place to land.
        var target = SafeReturn(returnUrl, "/");
        var path = target.Split('?')[0];
        return LocalRedirect(path.EndsWith("/Details", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/Edit", StringComparison.OrdinalIgnoreCase)
            ? path[..path.LastIndexOf('/')]
            : target);
    }
}
