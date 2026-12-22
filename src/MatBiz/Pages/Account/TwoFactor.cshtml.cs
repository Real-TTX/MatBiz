using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// The second step of the sign-in: the code of the authenticator app or a recovery code. Only here, and only with the ticket of the first step,
/// a session with a second step opens. A wrong code counts towards the lock like a wrong password.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(AccountServices.SignInLimit)]
internal sealed class TwoFactorModel(SignInService signIn, TwoFactorTicket ticket) : AccountPageModel
{
    [BindProperty]
    public string? Code { get; set; }

    public IActionResult OnGet() => ticket.Read(HttpContext) is null ? LocalRedirect(SignInGate.LoginPath) : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (ticket.Read(HttpContext) is not var (personId, returnUrl))
        {
            return LocalRedirect(SignInGate.LoginPath);
        }

        if (string.IsNullOrWhiteSpace(Code))
        {
            AddError(nameof(Code), Text.T("account.Error.CodeRequired"));
            return Page();
        }

        if (!await signIn.VerifySecondFactorAsync(personId, Code, Ct))
        {
            AddError(nameof(Code), Text.T(await signIn.IsLockedOutAsync(personId, Ct) ? "account.Login.Locked" : "account.TwoFactor.Wrong"));
            Code = null;
            return Page();
        }

        ticket.Clear(HttpContext);
        return await SignInAsync(signIn, personId, returnUrl);
    }
}
