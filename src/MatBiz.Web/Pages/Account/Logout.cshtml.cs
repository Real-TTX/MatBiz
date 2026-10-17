using MatBiz.Web.Services;
using MatBiz.Sdk.Ui;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Services.Auth;
using MatPlatform;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Account;

public sealed class LogoutModel(SignInService signIn, IAuditLog audit, MatPlatformSettings platform) : PageModelBase
{
    /// <summary>Signing out changes state, so it is a POST (with the anti-forgery token of the menu): a link from another site cannot do it.</summary>
    public IActionResult OnGet() => RedirectToPage("/Index");

    public async Task<IActionResult> OnPostAsync()
    {
        await audit.WriteAsync("signout");
        var idToken = await signIn.EndSessionAsync(HttpContext);
        MatIdentityPendingLink.Clear(HttpContext);

        // A session that came from MatIdentity ends there too (end-session endpoint); it sends the browser back to the sign-in page with ?signedOut=1.
        if (platform.IdentityEnabled && !string.IsNullOrEmpty(idToken))
        {
            return MatIdentitySignIn.SignOutAtIdentity(HttpContext, idToken);
        }

        // With MatIdentity the sign-in page would go straight back to it: ?signedOut=1 stops that.
        return platform.IdentityEnabled ? LocalRedirect("/Account/Login?signedOut=1") : RedirectToPage("/Account/Login");
    }
}
