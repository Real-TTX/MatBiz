using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Accounts;
using MatPlatform;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// Signs out (<c>POST /Account/Logout</c>, with the antiforgery token of a form): the session row ends, so a kept cookie is worthless. A session that
/// came through MatIdentity goes on to the sign-out there (C-02); with MatIdentity on, a local session lands on the sign-in with <c>?signedOut=1</c>
/// (no automatic sign-in).
/// </summary>
internal sealed class LogoutModel(SignInService signIn, MatPlatformSettings platform) : AccountPageModel
{
    /// <summary>A link cannot sign anybody out: a GET goes to the start.</summary>
    public IActionResult OnGet() => LocalRedirect("/");

    public async Task<IActionResult> OnPostAsync()
    {
        string? idToken = null;
        if (SessionCookie.Token(HttpContext) is { } token)
        {
            idToken = platform.IdentityEnabled ? await signIn.IdTokenOfAsync(token, Ct) : null;
            await signIn.EndSessionAsync(token, Ct);
        }

        await SessionCookie.SignOutAsync(HttpContext);
        MatIdentityPendingLink.Clear(HttpContext);
        if (!string.IsNullOrEmpty(idToken))
        {
            return MatIdentitySignIn.SignOutAtIdentity(HttpContext, idToken);
        }

        return LocalRedirect(platform.IdentityEnabled ? SignInGate.LoginPath + "?signedOut=1" : SignInGate.LoginPath);
    }
}

/// <summary>
/// Keeps the theme the person chose with the theme button (<c>POST /Account/Theme</c>, <c>theme=system|light|dark</c>, MatUi's
/// <c>data-theme-save-url</c>): the next page draws it from the account.
/// </summary>
internal sealed class ThemeModel(IAccounts accounts) : AccountPageModel
{
    public IActionResult OnGet() => LocalRedirect("/Account/Profile");

    public async Task<IActionResult> OnPostAsync(string? theme)
    {
        if (await accounts.OwnAsync(Ct) is { } own)
        {
            await accounts.SaveOwnProfileAsync(new ProfileInput { Name = own.Name, Language = own.Language, TimeZone = own.TimeZone, Theme = AccountThemes.Normalize(theme) }, Ct);
        }

        return new NoContentResult();
    }
}
