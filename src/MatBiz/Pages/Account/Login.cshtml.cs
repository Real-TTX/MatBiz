using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// The local sign-in with e-mail and password (port of generation 2, without MatIdentity: C-02). Which of the two was wrong is never said; with a
/// second step the person goes on to <c>/Account/TwoFactor</c>. While there is no administrator the page leads to the setup.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(AccountServices.SignInLimit)]
internal sealed class LoginModel(SignInService signIn, SetupService setup, TwoFactorTicket ticket, IBizHost host) : AccountPageModel
{
    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (await setup.IsNeededAsync(Ct))
        {
            return LocalRedirect("/Account/Setup");
        }

        return host.Actor.PersonId is not null ? LocalRedirect(SafeReturn(ReturnUrl)) : Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (string.IsNullOrWhiteSpace(Email))
        {
            AddError(nameof(Email), Text.T("account.Error.EmailRequired"));
        }

        if (string.IsNullOrEmpty(Password))
        {
            AddError(nameof(Password), Text.T("account.Error.PasswordRequired"));
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var result = await signIn.CheckPasswordAsync(Email, Password, Ct);
        switch (result.Outcome)
        {
            case SignInOutcome.SecondFactor:
                ticket.Issue(HttpContext, result.PersonId!.Value, ReturnUrl);
                return LocalRedirect("/Account/TwoFactor");

            case SignInOutcome.Success:
                return await SignInAsync(signIn, result.PersonId!.Value, ReturnUrl);

            case SignInOutcome.LockedOut:
                AddError(null, Text.T("account.Login.Locked"));
                break;

            case SignInOutcome.Inactive:
                AddError(null, Text.T("account.Login.Inactive"));
                break;

            default:
                AddError(null, Text.T("account.Login.Invalid"));
                break;
        }

        Password = null;
        return Page();
    }
}
