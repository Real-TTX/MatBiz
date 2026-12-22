using MatBiz.Contracts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// The link of a mail that sets a password (<c>/Account/Reset?token=…</c>, K-24): "Forgot your password?" (30 minutes) or an invitation (7 days). It
/// works once; the new password ends every session of the person and signs it in here. A second step that is set up stays: the sign-in asks for
/// its code first. The page sends no Referer, so the key does not leave with a link.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(AccountServices.SignInLimit)]
internal sealed class ResetModel(AccountMailService accounts, SignInService signIn, TwoFactorTicket ticket) : AccountPageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public string? PasswordRepeat { get; set; }

    /// <summary>The link while it works; null when it is used, expired or unknown.</summary>
    public AccountLinkDto? Link { get; private set; }

    public bool IsInvitation => Link?.IsInvitation == true;

    public async Task<IActionResult> OnGetAsync()
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Link = await accounts.FindLinkAsync(Token, Ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Link = await accounts.FindLinkAsync(Token, Ct);
        if (Link is null)
        {
            return Page();
        }

        if (string.IsNullOrEmpty(Password))
        {
            AddError(nameof(Password), Text.T("account.Error.PasswordRequired"));
        }
        else if (!string.Equals(Password, PasswordRepeat, StringComparison.Ordinal))
        {
            AddError(nameof(PasswordRepeat), Text.T("account.Error.PasswordMismatch"));
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        PasswordSet? set;
        try
        {
            set = await accounts.SetPasswordAsync(Token, Password, Ct);
        }
        catch (BizException ex)
        {
            ShowError(ex);
            return Page();
        }

        if (set is null)
        {
            Link = null;
            return Page();
        }

        if (set.HasSecondStep)
        {
            ticket.Issue(HttpContext, set.PersonId, "/");
            return LocalRedirect("/Account/TwoFactor");
        }

        Flash(Text.T("account.Reset.Done"));
        return await SignInAsync(signIn, set.PersonId, "/");
    }
}
