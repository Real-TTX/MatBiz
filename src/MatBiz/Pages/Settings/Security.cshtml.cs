using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings;

/// <summary>The rules of the sign-in (<c>/Settings/Security</c>): the days of a session and who must set up a second step; only for an administrator.</summary>
internal sealed class SecurityModel(SecurityPolicyService policy) : UiPageModel
{
    [BindProperty]
    public int SessionDays { get; set; } = SecurityPolicyDto.DefaultSessionDays;

    [BindProperty]
    public string? RequireTotp { get; set; } = nameof(SecondStepPolicy.Off);

    public async Task OnGetAsync()
    {
        var current = await policy.GetAsync(Ct);
        (SessionDays, RequireTotp) = (current.SessionDays, current.RequireTotp.ToString());
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var require = Enum.TryParse<SecondStepPolicy>(RequireTotp, out var parsed) ? parsed : (SecondStepPolicy)(-1);
        try
        {
            await policy.SaveAsync(new SecurityPolicyInput(SessionDays, require), Ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }

        Flash(Text.T("account.Policy.Saved"));
        return LocalRedirect("/Settings/Security");
    }
}
