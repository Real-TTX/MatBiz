using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatPlatform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// The sign-in (port of generation 2). The local form with e-mail and password: which of the two was wrong is never said; with a second step the
/// person goes on to <c>/Account/TwoFactor</c>; while there is no administrator the page leads to the setup. With MatIdentity (C-02,
/// <c>MATIDENTITY_AUTHORITY</c>) a visit goes straight on to MatIdentity (code flow with PKCE, the way back kept); <c>?local=1</c> shows the local form
/// (the way in when MatIdentity is down), <c>?signedOut=1</c> and <c>?ssoError=1</c> stop the automatic sign-in, <c>?unverified=1</c> says that
/// MatIdentity has not confirmed the address, <c>?link=1</c> shows a pending link (<see cref="MatIdentityPendingLink"/>): the local sign-in of exactly
/// that account links it, Cancel drops it.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(AccountServices.SignInLimit)]
internal sealed class LoginModel(SignInService signIn, SetupService setup, TwoFactorTicket ticket, IBizHost host, MatPlatformSettings platform, AccountMailService accountMail, ILogger<LoginModel> logger)
    : AccountPageModel
{
    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    /// <summary>The sign-in through MatIdentity is on.</summary>
    public bool IdentityEnabled => platform.IdentityEnabled;

    /// <summary><c>?local=1</c>: the local form also with MatIdentity.</summary>
    public bool Local { get; private set; }

    /// <summary><c>?signedOut=1</c>: back from the sign-out, no automatic sign-in.</summary>
    public bool SignedOut { get; private set; }

    /// <summary><c>?ssoError=1</c>: the sign-in at MatIdentity failed or MatIdentity cannot be reached.</summary>
    public bool SsoError { get; private set; }

    /// <summary><c>?unverified=1</c>: MatIdentity has not confirmed the address of an existing account, so nothing was linked.</summary>
    public bool Unverified { get; private set; }

    /// <summary>The pending link of this browser (<c>?link=1</c>).</summary>
    public MatIdentityPendingLink? PendingLink { get; private set; }

    /// <summary><c>?link=1</c> without a pending link: it expired (10 minutes) or was cancelled.</summary>
    public bool LinkExpired { get; private set; }

    /// <summary>Whether the page shows the local form (always without MatIdentity).</summary>
    public bool ShowLocalForm => !IdentityEnabled || Local;

    /// <summary>The address that starts the sign-in at MatIdentity, with the same way back.</summary>
    public string IdentitySignInUrl => WithReturn(SignInGate.LoginPath);

    /// <summary>The address of the local form, with the same way back.</summary>
    public string LocalSignInUrl => WithReturn(SignInGate.LoginPath + "?local=1");

    /// <summary>Whether "Forgot your password?" is offered (K-24): only with mail and the public address.</summary>
    public bool CanReset { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        Prepare();
        CanReset = await accountMail.IsAvailableAsync(Ct);
        if (await setup.IsNeededAsync(Ct))
        {
            return LocalRedirect("/Account/Setup");
        }

        if (host.Actor.PersonId is not null)
        {
            return LocalRedirect(SafeReturn(ReturnUrl));
        }

        // straight on to MatIdentity, no local form in the way
        if (IdentityEnabled && !Local && !SignedOut && !SsoError)
        {
            try
            {
                await HttpContext.ChallengeAsync(MatIdentitySignIn.Scheme, new AuthenticationProperties { RedirectUri = SafeReturn(ReturnUrl) });
                return new EmptyResult();
            }
            catch (InvalidOperationException ex)
            {
                // MatIdentity cannot be reached (its configuration cannot be read): the local form is the way in
                logger.LogWarning(ex, "MatIdentity is not reachable, showing the local sign-in");
                Local = true;
                SsoError = true;
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        // a posted form is the local sign-in; on an error it shows the form again
        Prepare();
        CanReset = await accountMail.IsAvailableAsync(Ct);
        Local = true;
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
                // a pending link waits for the code (the base's SignInAsync takes it there)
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

    /// <summary>Cancel on <c>?link=1</c>: nothing is linked, the pending link is gone.</summary>
    public IActionResult OnPostCancelLink()
    {
        MatIdentityPendingLink.Clear(HttpContext);
        return LocalRedirect(LocalSignInUrl);
    }

    private void Prepare()
    {
        Local = Flag("local");
        SignedOut = Flag("signedOut");
        SsoError = Flag("ssoError");
        Unverified = Flag("unverified");
        PendingLink = MatIdentityPendingLink.Peek(HttpContext);
        LinkExpired = PendingLink is null && Flag("link");
        if (PendingLink is not null && string.IsNullOrEmpty(Email))
        {
            Email = PendingLink.Email;
        }
    }

    /// <summary>A flag in the query: <c>1</c> or <c>true</c>.</summary>
    private bool Flag(string name) => Request.Query[name].ToString() is "1" or "true" or "True";

    private string WithReturn(string path) =>
        string.IsNullOrWhiteSpace(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl)
            ? path
            : path + (path.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "returnUrl=" + Uri.EscapeDataString(ReturnUrl);
}
