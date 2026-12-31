using MatBiz.Contracts;
using MatBiz.Contracts.Editions;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Pages.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// The first start (<c>/Account/Setup</c>): the first company with its industry (K-22, "own choice" chosen at first), the first administrator,
/// its membership, then signed in. When the industry could not be applied in full, the page "Module" says what is missing. Gone once there is
/// an administrator.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(AccountServices.SignInLimit)]
internal sealed class SetupModel(SetupService setup, SignInService signIn, CompanyCreationService creation, IBizHost host, TillPractice till) : AccountPageModel
{
    /// <summary>Where a setup goes whose industry was not applied in full.</summary>
    public const string ModulesPath = "/Settings/Modules";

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

    /// <summary>The industry of the first company; empty for "own choice".</summary>
    [BindProperty]
    public string? Edition { get; set; }

    /// <summary>The industries to choose from.</summary>
    public IReadOnlyList<EditionChoiceDto> Choices { get; private set; } = [];

    /// <summary>The choice as the partial <c>_EditionChoice</c> draws it.</summary>
    public EditionChoiceView EditionChoice => new(Choices, Edition) { Practice = till.EditionsIn(null) };

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await setup.IsNeededAsync(Ct))
        {
            return LocalRedirect(SignInGate.LoginPath);
        }

        await LoadChoicesAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await setup.IsNeededAsync(Ct))
        {
            return LocalRedirect(SignInGate.LoginPath);
        }

        SetupResult result;
        try
        {
            result = await setup.RunAsync(
                new SetupInput { Company = Company, Name = Name, Email = Email, Password = Password, PasswordRepeat = PasswordRepeat, EditionId = Edition },
                Ct);
        }
        catch (BizException ex)
        {
            ShowError(ex);
            Password = PasswordRepeat = null;
            await LoadChoicesAsync();
            return Page();
        }

        if (!result.Edition.Succeeded)
        {
            FlashError(Text.T("account.Setup.EditionProblems", string.Join(" ", result.Edition.Problems.Select(p => p.Message))));
            return await SignInAsync(signIn, result.PersonId, ModulesPath);
        }

        return await SignInAsync(signIn, result.PersonId, "/");
    }

    // before the sign-in nobody acts: the names in the language of the browser
    private async Task LoadChoicesAsync()
    {
        using (host.RunAs(BizActor.Nobody with { Language = BizLanguages.Current }))
        {
            Choices = await creation.ChoicesAsync(Ct);
        }
    }
}
