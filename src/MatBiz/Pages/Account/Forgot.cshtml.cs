using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// "Forgot your password?" (<c>/Account/Forgot</c>, K-24): a link by mail. The answer is the same whether an account exists or not, and the mail
/// is only queued (no difference in time). Offered only with mail and the public address; without them the page leads back to the sign-in. While mails
/// wait it stays as it is: the mail to an account that is there may have begun the pause (C-05).
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(AccountServices.SignInLimit)]
internal sealed class ForgotModel(AccountMailService accounts) : AccountPageModel
{
    [BindProperty]
    public string? Email { get; set; }

    /// <summary>The form was sent: the page says the one sentence.</summary>
    public bool Sent { get; private set; }

    public async Task<IActionResult> OnGetAsync() =>
        await accounts.IsAvailableAsync(Ct) ? Page() : LocalRedirect(SignInGate.LoginPath);

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await accounts.IsAvailableAsync(Ct))
        {
            return LocalRedirect(SignInGate.LoginPath);
        }

        if (string.IsNullOrWhiteSpace(Email))
        {
            AddError(nameof(Email), Text.T("account.Error.EmailRequired"));
            return Page();
        }

        await accounts.RequestResetAsync(Email, Ct);
        Sent = true;
        return Page();
    }
}
