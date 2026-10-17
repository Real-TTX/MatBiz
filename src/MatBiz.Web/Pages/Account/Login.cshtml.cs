using System.ComponentModel.DataAnnotations;
using MatBiz.Web.Services;
using MatBiz.Sdk.Ui;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Services.Auth;
using MatPlatform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Account;

/// <summary>
/// The local sign-in with address and password. With MatIdentity configured (<c>MATIDENTITY_AUTHORITY</c>) a visit goes straight on to MatIdentity;
/// the local form stays reachable with <c>?local=1</c> (the way in when MatIdentity is down), <c>?signedOut=1</c> and <c>?ssoError=1</c> stop the automatic
/// sign-in. After a sign-in through MatIdentity whose address matches an account that is not linked yet the page shows <c>?local=1&amp;link=1</c>: a
/// sign-in of exactly that account (with its second factor, see <see cref="TwoFactorModel"/>) links it (<see cref="MatIdentityPendingLink"/>); another
/// account links nothing; Cancel deletes the pending link.
/// </summary>
[AllowAnonymous]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("signin")]
public sealed class LoginModel(SignInService signIn, UserService users, TwoFactorTicket ticket, IAuditLog audit, MatPlatformSettings platform, ILogger<LoginModel> logger)
    : PageModelBase
{
    public sealed class InputModel
    {
        [Required(ErrorMessage = "Bitte gib deine E-Mail-Adresse ein.")]
        [EmailAddress(ErrorMessage = "Das ist keine gültige E-Mail-Adresse.")]
        [Display(Name = "E-Mail-Adresse")]
        public string Email { get; set; } = "";

        [Required(ErrorMessage = "Bitte gib dein Passwort ein.")]
        [Display(Name = "Passwort")]
        public string Password { get; set; } = "";
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    /// <summary>True when the sign-in through MatIdentity is configured.</summary>
    public bool IdentityEnabled => platform.IdentityEnabled;

    /// <summary><c>?local=1</c>: the local form even when MatIdentity is configured.</summary>
    public bool Local { get; private set; }

    /// <summary><c>?signedOut=1</c>: back from the sign-out at MatIdentity, no automatic sign-in.</summary>
    public bool SignedOut { get; private set; }

    /// <summary><c>?ssoError=1</c>: the sign-in at MatIdentity failed or MatIdentity is not reachable.</summary>
    public bool SsoError { get; private set; }

    /// <summary>The pending link to an account of this address, when MatIdentity sent the person here to prove it (<c>?link=1</c>).</summary>
    public MatIdentityPendingLink? PendingLink { get; private set; }

    /// <summary><c>?link=1</c> without a pending link: it expired (10 minutes) or was cancelled.</summary>
    public bool LinkExpired { get; private set; }

    /// <summary>True when the page shows the local form (always without MatIdentity).</summary>
    public bool ShowLocalForm => !IdentityEnabled || Local;

    /// <summary>The address that starts the sign-in at MatIdentity and comes back to <see cref="ReturnUrl"/>.</summary>
    public string IdentitySignInUrl => string.IsNullOrWhiteSpace(ReturnUrl) ? "/Account/Login" : "/Account/Login?returnUrl=" + Uri.EscapeDataString(ReturnUrl);

    /// <summary>The address of the local form, with the same <see cref="ReturnUrl"/>.</summary>
    public string LocalSignInUrl => string.IsNullOrWhiteSpace(ReturnUrl) ? "/Account/Login?local=1" : "/Account/Login?local=1&returnUrl=" + Uri.EscapeDataString(ReturnUrl);

    public async Task<IActionResult> OnGetAsync()
    {
        Prepare();
        if (User.Identity?.IsAuthenticated == true)
        {
            return LocalRedirect(Landing());
        }

        // Auto login: straight on to MatIdentity, no local form in the way.
        if (IdentityEnabled && !Local && !SignedOut && !SsoError)
        {
            try
            {
                await HttpContext.ChallengeAsync(MatIdentitySignIn.Scheme, new AuthenticationProperties { RedirectUri = Landing() });
                return new EmptyResult();
            }
            catch (InvalidOperationException ex)
            {
                // MatIdentity cannot be reached (its configuration cannot be read): the local form is the way in.
                logger.LogWarning(ex, "MatIdentity is not reachable, showing the local sign-in");
                Local = true;
                SsoError = true;
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        // A posted form is the local sign-in; on an error it shows the form again.
        Prepare();
        Local = true;
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var result = await signIn.CheckPasswordAsync(Input.Email, Input.Password, HttpContext.RequestAborted);
        switch (result.Outcome)
        {
            case SignInOutcome.SecondFactor:
                // A pending link waits for the second factor (TwoFactorModel takes it there).
                ticket.Issue(HttpContext, result.User!.Id, ReturnUrl);
                return RedirectToPage("/Account/TwoFactor");

            case SignInOutcome.Success:
                var (user, idToken, linked) = await LinkPendingAsync(HttpContext, users, result.User!, logger);
                await signIn.StartSessionAsync(HttpContext, user, HttpContext.RequestAborted, idToken);
                await audit.WriteAsync("signin", "User", user.Id, user.Email);
                if (linked)
                {
                    Flash("Dein Konto ist jetzt mit MatIdentity verbunden.");
                }

                return LocalRedirect(Landing());

            case SignInOutcome.LockedOut:
                ModelState.AddModelError(string.Empty, "Zu viele Fehlversuche. Das Konto ist für einige Minuten gesperrt.");
                return Page();

            case SignInOutcome.Inactive:
                ModelState.AddModelError(string.Empty, "Dieses Konto ist deaktiviert. Bitte wende dich an die Administration.");
                return Page();

            default:
                ModelState.AddModelError(string.Empty, "E-Mail-Adresse oder Passwort stimmen nicht.");
                return Page();
        }
    }

    /// <summary>Cancel on <c>?link=1</c>: the account is not linked, the pending link is deleted.</summary>
    public IActionResult OnPostCancelLink()
    {
        MatIdentityPendingLink.Clear(HttpContext);
        return Redirect(LocalSignInUrl);
    }

    /// <summary>
    /// After a local sign-in (with the second factor, if any): a pending link of MatIdentity made for exactly this account links it and hands over the ID token
    /// for the session. The pending link is deleted either way, so another account never gets it.
    /// </summary>
    internal static async Task<(Data.Entities.User User, string? IdToken, bool Linked)> LinkPendingAsync(HttpContext http, UserService users, Data.Entities.User user, ILogger logger)
    {
        if (MatIdentityPendingLink.TakeFor(http, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)) is not { } pending)
        {
            return (user, null, false);
        }

        var linked = await users.LinkExternalAsync(user, new ExternalIdentity(pending.Subject, pending.Email, pending.Name, pending.PreferredUserName, pending.Role), http.RequestAborted);
        if (linked is null)
        {
            logger.LogWarning("User {UserId} signed in, but was not linked with MatIdentity: the account or the subject is linked already", user.Id);
            return (user, null, false);
        }

        return (linked, pending.IdToken, true);
    }

    private void Prepare()
    {
        ViewData["Title"] = "Anmelden";
        Local = QueryFlag("local");
        SignedOut = QueryFlag("signedOut");
        SsoError = QueryFlag("ssoError");
        PendingLink = MatIdentityPendingLink.Peek(HttpContext);
        LinkExpired = PendingLink is null && QueryFlag("link");
        if (PendingLink is not null && string.IsNullOrEmpty(Input.Email))
        {
            Input.Email = PendingLink.Email ?? "";
        }
    }

    /// <summary>A flag in the query: <c>1</c> or <c>true</c>.</summary>
    private bool QueryFlag(string name) => Request.Query[name].ToString() is "1" or "true" or "True";

    private string Landing() => SafeReturn(ReturnUrl, "/");
}
