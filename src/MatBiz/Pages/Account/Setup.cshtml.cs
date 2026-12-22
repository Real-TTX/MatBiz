using MatBiz.Contracts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBiz.Host.Pages.Account;

/// <summary>The first start (<c>/Account/Setup</c>): the first company, the first administrator, its membership, then signed in. Gone once there is an administrator.</summary>
[AllowAnonymous]
[EnableRateLimiting(AccountServices.SignInLimit)]
internal sealed class SetupModel(SetupService setup, SignInService signIn) : AccountPageModel
{
    [BindProperty]
    public string? Company { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public string? PasswordRepeat { get; set; }

    public async Task<IActionResult> OnGetAsync() =>
        await setup.IsNeededAsync(Ct) ? Page() : LocalRedirect(SignInGate.LoginPath);

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await setup.IsNeededAsync(Ct))
        {
            return LocalRedirect(SignInGate.LoginPath);
        }

        long personId;
        try
        {
            personId = await setup.RunAsync(new SetupInput { Company = Company, Name = Name, Email = Email, Password = Password, PasswordRepeat = PasswordRepeat }, Ct);
        }
        catch (BizException ex)
        {
            ShowError(ex);
            Password = PasswordRepeat = null;
            return Page();
        }

        return await SignInAsync(signIn, personId, "/");
    }
}
