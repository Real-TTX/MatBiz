using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Account;

/// <summary>"Mein Konto" (<c>/Account/Profile</c>): name, language, time zone and theme of the person's own account; the address is the administrator's.</summary>
internal sealed class ProfileModel(IAccounts accounts) : AccountPageModel
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Language { get; set; }

    [BindProperty]
    public string? TimeZone { get; set; }

    [BindProperty]
    public string? Theme { get; set; }

    /// <summary>The address (shown, not posted).</summary>
    public string Email { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync()
    {
        if (await accounts.OwnAsync(Ct) is not { } own)
        {
            return NotFound();
        }

        (Name, Language, TimeZone, Theme, Email) = (own.Name, own.Language, own.TimeZone, own.Theme, own.Email);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await accounts.OwnAsync(Ct) is not { } own)
        {
            return NotFound();
        }

        Email = own.Email;
        try
        {
            await accounts.SaveOwnProfileAsync(new ProfileInput { Name = Name, Language = Language, TimeZone = TimeZone, Theme = Theme }, Ct);
        }
        catch (BizException ex)
        {
            ShowError(ex);
            return Page();
        }

        Flash(Text.In(Language ?? own.Language, "account.Profile.Saved"));
        return LocalRedirect("/Account/Profile");
    }
}
