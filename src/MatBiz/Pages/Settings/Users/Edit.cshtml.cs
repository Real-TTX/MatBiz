using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Lists;
using MatBiz.Host.Accounts;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using MatBiz.Host.Pages.Account;
using MatPlatform;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Users;

/// <summary>
/// An account (<c>/Settings/Users/Edit</c>), only for an administrator: name, address, role, active, a new password, the companies; lift the lock
/// and reset the second step. Without an id it creates one.
/// </summary>
internal sealed class EditModel(
    IAccounts accounts,
    TwoFactorService twoFactor,
    CompanyService companies,
    CompanyMemberService members,
    IBizHost host,
    IExternalSignIn external,
    MatAccess access) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Role { get; set; } = nameof(AccountRole.User);

    [BindProperty]
    public bool IsActive { get; set; } = true;

    [BindProperty]
    public string? Password { get; set; }

    /// <summary>The companies of the account, their ids joined by a comma (the picker posts them so).</summary>
    [BindProperty]
    public string? Companies { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The account as stored (shown, not posted); null for a new one.</summary>
    public AccountDto? Account { get; private set; }

    /// <summary>The link to MatIdentity (C-02); null when there is none.</summary>
    public IdentityLinkView? Identity { get; private set; }

    /// <summary>Every company to choose from.</summary>
    public IReadOnlyList<Choice> CompanyChoices { get; private set; } = [];

    /// <summary>Whether this is the administrator's own account.</summary>
    public bool IsMe => Account is not null && Account.PersonId == host.Actor.PersonId;

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            if (await accounts.GetAsync(id, Ct) is not { } account)
            {
                return NotFound();
            }

            Account = account;
            (Name, Email, Role, IsActive, Revision) = (account.Name, account.Email, account.Role.ToString(), account.IsActive, account.Revision);
            Companies = string.Join(',', account.CompanyIds);
            Identity = await IdentityLinkView.LoadAsync(access, account, Ct);
        }

        await LoadChoicesAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        AccountDto? stored = null;
        if (Id is { } existing && (stored = await accounts.GetAsync(existing, Ct)) is null)
        {
            return NotFound();
        }

        // a role MatIdentity sets is fixed here: the stored one stays, whatever was posted (C-02)
        var fixedRole = stored is not null && await IdentityLinkView.LoadAsync(access, stored, Ct) is { Decided: true };
        var input = new AccountInput
        {
            Name = Name,
            Email = Email,
            Role = fixedRole ? stored!.Role : Enum.TryParse<AccountRole>(Role, out var role) ? role : (AccountRole)(-1),
            IsActive = IsActive,
        };
        var wanted = (Companies ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => Guid.TryParse(c, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        AccountDto saved;
        try
        {
            saved = Id is { } id ? await accounts.SaveAsync(id, input, Revision, Ct) : await accounts.CreateAsync(input, Ct);
            if (!string.IsNullOrEmpty(Password))
            {
                await accounts.SetPasswordAsync(saved.Id, Password, Ct);
            }

            await members.SetCompaniesAsync(saved.PersonId, wanted, Ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            Account = Id is { } id ? await accounts.GetAsync(id, Ct) : null;
            Identity = Account is null ? null : await IdentityLinkView.LoadAsync(access, Account, Ct);
            Password = null;
            await LoadChoicesAsync();
            return Page();
        }

        Flash(Text.T(Id is null ? "account.Users.Created" : "account.Users.Saved", saved.Name));
        return LocalRedirect("/Settings/Users");
    }

    /// <summary>Lifts the lock of wrong passwords.</summary>
    public async Task<IActionResult> OnPostUnlockAsync()
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        await accounts.UnlockAsync(id, Ct);
        Flash(Text.T("account.Users.Unlocked"));
        return LocalRedirect("/Settings/Users/Edit?id=" + id);
    }

    /// <summary>Lifts the link to MatIdentity (C-02): only for an account with a local password.</summary>
    public async Task<IActionResult> OnPostUnlinkAsync()
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await external.UnlinkAsync(id, Ct);
            Flash(Text.T("identity.Account.Unlinked"));
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return LocalRedirect("/Settings/Users/Edit?id=" + id);
    }

    /// <summary>Removes the second step of the account; the person sets it up anew.</summary>
    public async Task<IActionResult> OnPostResetSecondStepAsync()
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        await twoFactor.ResetAsync(id, Ct);
        Flash(Text.T("account.Users.SecondStepReset"));
        return LocalRedirect("/Settings/Users/Edit?id=" + id);
    }

    private async Task LoadChoicesAsync()
    {
        var all = await companies.ListAsync(new CompanyQuery(Page: new PageQuery(1, PageQuery.MaxPageSize)), Ct);
        CompanyChoices = [.. all.Items.Select(c => new Choice(c.Id.ToString("D"), c.IsActive ? c.Name : Text.T("account.Users.InactiveCompany", c.Name)))];
    }
}
