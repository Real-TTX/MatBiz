using MatBiz.Contracts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// "Sicherheit" (<c>/Account/Security</c>): the own password, the second step (set up with a QR code, recovery codes, remove) and "end the other
/// sessions". Whom the rules want to have a second step lands here until it is set up.
/// </summary>
internal sealed class SecurityModel(IAccounts accounts, TwoFactorService twoFactor, SignInService signIn) : AccountPageModel
{
    [BindProperty]
    public string? Current { get; set; }

    [BindProperty]
    public string? New { get; set; }

    [BindProperty]
    public string? Repeat { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    /// <summary>Whether the account has a password (one of MatIdentity may have none: then it sets its first).</summary>
    public bool HasPassword { get; private set; }

    /// <summary>Whether the second step is on.</summary>
    public bool HasSecondStep { get; private set; }

    /// <summary>The rules want a second step the person does not have yet.</summary>
    public bool Required { get; private set; }

    /// <summary>The setup under way.</summary>
    public TwoFactorEnrollment? Enrollment { get; private set; }

    /// <summary>The QR code of <see cref="Enrollment"/> as an image address (data: URI of the SVG).</summary>
    public string? QrImage => Enrollment is null ? null : "data:image/svg+xml;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Enrollment.QrSvg));

    /// <summary>Recovery codes, shown once right after they were made.</summary>
    public IReadOnlyList<string>? RecoveryCodes { get; private set; }

    /// <summary>The recovery codes not used yet.</summary>
    public int RemainingCodes { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        Enrollment = HasSecondStep ? null : await twoFactor.PendingAsync(Ct);
        return Page();
    }

    /// <summary>A new password (after the current one); every other session ends.</summary>
    public async Task<IActionResult> OnPostPasswordAsync()
    {
        if (!string.Equals(New, Repeat, StringComparison.Ordinal))
        {
            AddError(nameof(Repeat), Text.T("account.Error.PasswordMismatch"));
            await LoadAsync();
            return Page();
        }

        try
        {
            await accounts.ChangeOwnPasswordAsync(Current, New ?? string.Empty, SessionCookie.Token(HttpContext), Ct);
        }
        catch (BizException ex)
        {
            ShowError(ex);
            await LoadAsync();
            return Page();
        }

        Flash(Text.T("account.Security.PasswordChanged"));
        return LocalRedirect(SignInGate.SecurityPath);
    }

    /// <summary>Starts the setup of the second step: the QR code.</summary>
    public async Task<IActionResult> OnPostBeginAsync()
    {
        try
        {
            Enrollment = await twoFactor.BeginEnrollmentAsync(Ct);
        }
        catch (BizException ex)
        {
            ShowError(ex);
        }

        await LoadAsync();
        return Page();
    }

    /// <summary>Confirms the setup with the first code and shows the recovery codes once.</summary>
    public async Task<IActionResult> OnPostConfirmAsync()
    {
        var codes = await twoFactor.ConfirmEnrollmentAsync(Code, Ct);
        if (codes is null)
        {
            AddError(nameof(Code), Text.T("account.Security.CodeWrong"));
            Enrollment = await twoFactor.PendingAsync(Ct);
        }

        RecoveryCodes = codes;
        Code = null;
        await LoadAsync();
        return Page();
    }

    /// <summary>Ten new recovery codes replace the old ones.</summary>
    public async Task<IActionResult> OnPostCodesAsync()
    {
        try
        {
            RecoveryCodes = await twoFactor.NewRecoveryCodesAsync(Ct);
        }
        catch (BizException ex)
        {
            ShowError(ex);
        }

        await LoadAsync();
        return Page();
    }

    /// <summary>Removes the second step.</summary>
    public async Task<IActionResult> OnPostDisableAsync()
    {
        await twoFactor.DisableAsync(Ct);
        Flash(Text.T("account.Security.SecondStepRemoved"));
        return LocalRedirect(SignInGate.SecurityPath);
    }

    /// <summary>Ends every session of the person but this one.</summary>
    public async Task<IActionResult> OnPostEndOthersAsync()
    {
        if (await accounts.OwnAsync(Ct) is { } own)
        {
            var ended = await signIn.EndAllSessionsAsync(own.PersonId, SessionCookie.Token(HttpContext), Ct);
            Flash(Text.T("account.Security.OthersEnded", ended));
        }

        return LocalRedirect(SignInGate.SecurityPath);
    }

    private async Task LoadAsync()
    {
        var own = await accounts.OwnAsync(Ct);
        HasPassword = own?.HasPassword == true;
        HasSecondStep = own?.HasSecondStep == true;
        Required = Session?.MustSetUpSecondStep == true && !HasSecondStep;
        RemainingCodes = HasSecondStep ? await twoFactor.RemainingRecoveryCodesAsync(Ct) : 0;
    }
}
