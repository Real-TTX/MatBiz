using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Editions;
using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Accounts.Security;
using MatBiz.Host.Data;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Accounts;

/// <summary>What the first start asks for (<c>/Account/Setup</c>).</summary>
internal sealed record SetupInput
{
    /// <summary>The name of the first company.</summary>
    public string? Company { get; init; }

    /// <summary>The name of the first administrator.</summary>
    public string? Name { get; init; }

    public string? Email { get; init; }

    public string? Password { get; init; }

    public string? PasswordRepeat { get; init; }

    /// <summary>The industry of the first company (K-22); null or empty for "own choice", every core module.</summary>
    public string? EditionId { get; init; }
}

/// <summary>What the setup made.</summary>
/// <param name="PersonId">The first administrator.</param>
/// <param name="Edition">What applying the industry to the first company did; its problems name what could not be switched on.</param>
internal sealed record SetupResult(long PersonId, EditionResultDto Edition);

/// <summary>Whether the first administrator exists: asked until the answer is yes, then never again (one per process).</summary>
internal sealed class SetupState
{
    private volatile bool _done;

    public bool Done => _done;

    public void MarkDone() => _done = true;
}

/// <summary>
/// The first start (port of generation 2's setup): while there is no administrator every page leads to <c>/Account/Setup</c>, which makes the first
/// company with its industry (K-22), the first administrator and its membership in one go. Without a screen (after MatDo) <see cref="SeedAdministratorAsync"/> makes the
/// administrator from the variables at the start.
/// </summary>
internal sealed class SetupService(
    HostDbContext db,
    IBizHost host,
    SetupState state,
    AccountService accounts,
    CompanyCreationService creation,
    CompanyMemberService members)
{
    /// <summary>The variable with the address of the administrator of a start without a screen.</summary>
    public const string AdminEmailVariable = "MATBIZ_ADMIN_EMAIL";

    /// <summary>The variable with the password of the administrator of a start without a screen.</summary>
    public const string AdminPasswordVariable = "MATBIZ_ADMIN_PASSWORD";

    /// <summary>The address when <see cref="AdminEmailVariable"/> is not set.</summary>
    public const string DefaultAdminEmail = "admin@matbiz.local";

    /// <summary>Whether the setup is still to be done: there is no active administrator.</summary>
    public async Task<bool> IsNeededAsync(CancellationToken ct = default)
    {
        if (state.Done)
        {
            return false;
        }

        if (await db.Account.AnyAsync(a => a.Role == AccountRole.Admin && a.IsActive, ct))
        {
            state.MarkDone();
            return false;
        }

        return true;
    }

    /// <summary>
    /// Makes the first company with its industry, the first administrator and its membership as the system. When applying the industry fails
    /// in part the rest stays done; the result names the problems.
    /// </summary>
    /// <exception cref="BizException"><c>setup_done</c>, or a rule of the input at its field.</exception>
    public async Task<SetupResult> RunAsync(SetupInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!await IsNeededAsync(ct))
        {
            throw new BizException("setup_done", "account.Error.SetupDone");
        }

        var company = (input.Company ?? string.Empty).Trim();
        if (company.Length == 0)
        {
            throw new BizException("required", "account.Error.CompanyRequired") { Field = nameof(SetupInput.Company) };
        }

        if (company.Length > Account.NameLength)
        {
            throw new BizException("too_long", "account.Error.TooLong", Account.NameLength) { Field = nameof(SetupInput.Company) };
        }

        if (PasswordRules.Check(input.Password, input.Email) is { } problem)
        {
            throw new BizException("weak_password", problem, PasswordRules.MinLength) { Field = nameof(SetupInput.Password) };
        }

        if (!string.Equals(input.Password, input.PasswordRepeat, StringComparison.Ordinal))
        {
            throw new BizException("mismatch", "account.Error.PasswordMismatch") { Field = nameof(SetupInput.PasswordRepeat) };
        }

        // the industry before anything is made: an unknown one makes neither account nor company
        creation.Check(input.EditionId);

        using (host.RunAs(BizActor.System(companyId: null)))
        {
            // the account first: its rules (address, name) speak before a company is made
            var admin = await accounts.CreateWithPasswordAsync(new AccountInput { Name = input.Name, Email = input.Email, Role = AccountRole.Admin }, input.Password!, ct);
            CompanyCreatedDto made;
            try
            {
                made = await creation.CreateAsync(new CompanyInput { Name = company }, input.EditionId, ct);
            }
            catch (BizException ex) when (ex.Field == nameof(CompanyInput.Name))
            {
                throw new BizException(ex.Code, ex.TextKey, [.. ex.Args]) { Field = nameof(SetupInput.Company) };
            }

            await members.SetCompaniesAsync(admin.PersonId, [made.CompanyId], ct);
            state.MarkDone();
            return new SetupResult(admin.PersonId, made.Edition);
        }
    }

    /// <summary>
    /// A start without a screen (Mattiverse sets the password): while there is no account at all the administrator <paramref name="email"/>
    /// (or <see cref="DefaultAdminEmail"/>) is made with <paramref name="password"/>, without a company (it lands on the page of a new
    /// company). Without a password, or with an account there, nothing changes.
    /// </summary>
    /// <returns>Whether the administrator was made.</returns>
    public async Task<bool> SeedAdministratorAsync(string? email, string? password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(password) || await db.Account.IgnoreQueryFilters().AnyAsync(ct))
        {
            return false;
        }

        using (host.RunAs(BizActor.System(companyId: null)))
        {
            await accounts.CreateWithPasswordAsync(
                new AccountInput { Name = "Administrator", Email = string.IsNullOrWhiteSpace(email) ? DefaultAdminEmail : email, Role = AccountRole.Admin },
                password,
                ct);
        }

        state.MarkDone();
        return true;
    }
}

/// <summary>The rules of the sign-in (<c>/Settings/Security</c>): the days of a session and who must set up a second step.</summary>
internal sealed class SecurityPolicyService(HostDbContext db, IBizHost host, SessionCache cache)
{
    /// <summary>The rules; the defaults while nobody saved them.</summary>
    public async Task<SecurityPolicyDto> GetAsync(CancellationToken ct = default)
    {
        var row = await db.SecurityPolicy.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        return row is null
            ? new SecurityPolicyDto(SecurityPolicyDto.DefaultSessionDays, SecondStepPolicy.Off, 0)
            : new SecurityPolicyDto(row.SessionDays, row.RequireTotp, row.Revision);
    }

    /// <summary>Saves the rules (only an administrator); every session is checked anew at once.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>out_of_range</c> (at <c>SessionDays</c>), <c>invalid</c>.</exception>
    public async Task<SecurityPolicyDto> SaveAsync(SecurityPolicyInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!host.Actor.IsAdmin)
        {
            throw AccountService.Forbidden();
        }

        if (input.SessionDays is < SecurityPolicyDto.MinSessionDays or > SecurityPolicyDto.MaxSessionDays)
        {
            throw new BizException("out_of_range", "account.Error.SessionDays", SecurityPolicyDto.MinSessionDays, SecurityPolicyDto.MaxSessionDays) { Field = nameof(SecurityPolicyInput.SessionDays) };
        }

        if (!Enum.IsDefined(input.RequireTotp))
        {
            throw new BizException("invalid", "account.Error.PolicyInvalid") { Field = nameof(SecurityPolicyInput.RequireTotp) };
        }

        var row = await db.SecurityPolicy.OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new SecurityPolicy();
            db.SecurityPolicy.Add(row);
        }

        row.SessionDays = input.SessionDays;
        row.RequireTotp = input.RequireTotp;
        await db.SaveChangesAsync(ct);
        cache.InvalidateAll();
        return new SecurityPolicyDto(row.SessionDays, row.RequireTotp, row.Revision);
    }
}

/// <summary>The preferences of the person who acts (<see cref="IPersonPreferences"/>), in <c>host.AccountPreference</c>.</summary>
internal sealed class PersonPreferences(HostDbContext db, IBizHost host) : IPersonPreferences
{
    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (host.Actor.PersonId is not { } personId)
        {
            return null;
        }

        return await db.AccountPreference.AsNoTracking().Where(p => p.AccountId == personId && p.Key == key).Select(p => p.Value).FirstOrDefaultAsync(ct);
    }

    public async Task SetAsync(string key, string? value, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (host.Actor.PersonId is not { } personId)
        {
            return;
        }

        if (key.Length > AccountPreference.KeyLength || value?.Length > AccountPreference.ValueLength)
        {
            throw new BizException("too_long", "account.Error.PreferenceTooLong");
        }

        var row = await db.AccountPreference.FirstOrDefaultAsync(p => p.AccountId == personId && p.Key == key, ct);
        if (value is null)
        {
            if (row is not null)
            {
                db.AccountPreference.Remove(row);
                await db.SaveChangesAsync(ct);
            }

            return;
        }

        if (row is null)
        {
            db.AccountPreference.Add(new AccountPreference { AccountId = personId, Key = key, Value = value });
        }
        else
        {
            row.Value = value;
        }

        await db.SaveChangesAsync(ct);
    }
}
