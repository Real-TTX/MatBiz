using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Lists;
using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Accounts.Security;
using MatBiz.Host.Data;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Accounts;

/// <summary>
/// The accounts of the standalone MatBiz behind the seam <see cref="IAccounts"/> (K-03): the one place that knows their rules (a unique
/// address, the password rules, the last active administrator). Administrators manage accounts; a person changes its own profile and password.
/// </summary>
internal sealed class AccountService(
    HostDbContext db,
    IBizHost host,
    SignInService signIn,
    SessionCache cache,
    CompanyMemberService members,
    IAuditLog audit,
    IAccountInvitations invitations) : IAccounts
{
    /// <summary>The kind of record of an account (audit log).</summary>
    public const string RecordType = "host.account";

    /// <summary>The time zone of a new account.</summary>
    public const string DefaultTimeZone = "Europe/Berlin";

    private DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------------------------------------------------- persons

    public async Task<IReadOnlyList<PersonDto>> FindAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return [];
        }

        var wanted = ids.Distinct().ToList();
        var rows = await db.Account.AsNoTracking().Where(a => wanted.Contains(a.Id)).ToListAsync(ct);
        return [.. rows.Select(Person)];
    }

    public async Task<PersonDto?> FindByEmailAsync(string email, CancellationToken ct = default)
    {
        var normalized = EmailAddress.Normalize(email);
        if (normalized.Length == 0)
        {
            return null;
        }

        var account = await db.Account.AsNoTracking().FirstOrDefaultAsync(a => a.Email == normalized, ct);
        return account is null ? null : Person(account);
    }

    public Task<bool> AnyAdministratorAsync(CancellationToken ct = default) =>
        db.Account.AnyAsync(a => a.Role == AccountRole.Admin && a.IsActive, ct);

    public Task<int> CountLinkedAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        return db.Account.CountAsync(a => a.IdentitySubject != null, ct);
    }

    /// <summary>The subjects of MatIdentity the accounts are linked to (only an administrator; the card "MatIdentity" of C-10).</summary>
    public async Task<IReadOnlyList<string>> LinkedSubjectsAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        return await db.Account.AsNoTracking().Where(a => a.IdentitySubject != null).Select(a => a.IdentitySubject!).ToListAsync(ct);
    }

    public Task<string?> IdentitySubjectAsync(long personId, CancellationToken ct = default) =>
        db.Account.AsNoTracking().Where(a => a.Id == personId).Select(a => a.IdentitySubject).FirstOrDefaultAsync(ct);

    /// <summary>The person whose account is linked to the subject <paramref name="subject"/> of MatIdentity (C-02); null for none (C-01, <c>/api/quotas/{subject}</c>).</summary>
    public async Task<long?> PersonOfSubjectAsync(string subject, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(subject)
            ? null
            : await db.Account.AsNoTracking().Where(a => a.IdentitySubject == subject).Select(a => (long?)a.Id).FirstOrDefaultAsync(ct);

    // ------------------------------------------------------------------------------------------------------------- administration

    public async Task<PageResult<AccountListItemDto>> ListAsync(AccountQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        RequireAdmin();
        var page = (query.Page ?? new PageQuery()).Normalized();
        var all = db.Account.AsNoTracking();
        var total = await all.CountAsync(ct);
        var rows = all;
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var like = "%" + query.Search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            rows = rows.Where(a => EF.Functions.ILike(a.DisplayName, like) || EF.Functions.ILike(a.Email, like));
        }

        if (query.Role is { } role)
        {
            rows = rows.Where(a => a.Role == role);
        }

        if (query.Active is { } active)
        {
            rows = rows.Where(a => a.IsActive == active);
        }

        var matching = await rows.CountAsync(ct);
        var now = Now;
        var items = await rows.OrderBy(a => a.DisplayName).ThenBy(a => a.Id)
            .Skip(page.Skip).Take(page.PageSize)
            .Select(a => new AccountListItemDto(
                a.AppId,
                a.Id,
                a.DisplayName,
                a.Email,
                a.Role,
                a.IsActive,
                a.Totp != null && a.Totp.IsConfirmed,
                a.LockoutEndDate > now,
                a.LastSignInDate,
                a.PasswordHash == null && db.AccountLink.Any(l => l.AccountId == a.Id && l.Purpose == AccountLinkPurpose.Invitation && l.UsedAt == null)))
            .ToListAsync(ct);
        return new PageResult<AccountListItemDto>(items, total, matching, page.Page, page.PageSize);
    }

    public async Task<AccountDto?> GetAsync(Guid appId, CancellationToken ct = default)
    {
        RequireAdmin();
        var account = await db.Account.AsNoTracking().Include(a => a.Totp).FirstOrDefaultAsync(a => a.AppId == appId, ct);
        return account is null ? null : await DtoAsync(account, ct);
    }

    public async Task<AccountDto> CreateAsync(AccountInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireAdmin();
        var account = new Account { Language = BizLanguages.Default, TimeZone = DefaultTimeZone };
        await ApplyAsync(account, input, ct);

        // K-24: an account for an invitation only when the invitation can go out
        if (input.Invite && !await invitations.IsAvailableAsync(ct))
        {
            throw new BizException("invite_unavailable", "account.Invite.Unavailable") { Field = "Invite" };
        }

        await CreateRowAsync(account, ct);
        return await DtoAsync(account, ct);
    }

    public async Task<AccountDto> SaveAsync(Guid appId, AccountInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireAdmin();
        var account = await LoadAsync(appId, ct);
        db.ExpectRevision(account, revision);
        var wasActive = account.IsActive;
        await GuardLastAdministratorAsync(account, input.Role, input.IsActive, ct);
        await ApplyAsync(account, input, ct);
        await SaveChangedAsync(account, wasActive, ct);
        return await DtoAsync(account, ct);
    }

    public async Task<AccountDto> SetActiveAsync(Guid appId, bool active, CancellationToken ct = default)
    {
        RequireAdmin();
        var account = await LoadAsync(appId, ct);
        var wasActive = account.IsActive;
        await GuardLastAdministratorAsync(account, account.Role, active, ct);
        account.IsActive = active;
        await SaveChangedAsync(account, wasActive, ct);
        return await DtoAsync(account, ct);
    }

    public async Task SetPasswordAsync(Guid appId, string password, CancellationToken ct = default)
    {
        RequireAdmin();
        var account = await LoadAsync(appId, ct);
        CheckPassword(password, account.Email, "Password");
        await ChangePasswordAsync(account, password, keepSession: null, ct);
    }

    public async Task UnlockAsync(Guid appId, CancellationToken ct = default)
    {
        RequireAdmin();
        var account = await LoadAsync(appId, ct);
        account.FailedSignIns = 0;
        account.LockoutEndDate = null;
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- the own account

    public async Task<AccountDto?> OwnAsync(CancellationToken ct = default)
    {
        if (host.Actor.PersonId is not { } personId)
        {
            return null;
        }

        var account = await db.Account.AsNoTracking().Include(a => a.Totp).FirstOrDefaultAsync(a => a.Id == personId, ct);
        return account is null ? null : await DtoAsync(account, ct);
    }

    public async Task<AccountDto> SaveOwnProfileAsync(ProfileInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var account = await OwnRowAsync(ct);
        account.DisplayName = Name(input.Name);
        account.Language = Language(input.Language ?? account.Language);
        account.TimeZone = Zone(input.TimeZone ?? account.TimeZone);
        account.Theme = input.Theme is null ? account.Theme : AccountThemes.Normalize(input.Theme);
        await db.SaveChangesAsync(ct);
        cache.InvalidateUser(account.Id);
        return await DtoAsync(account, ct);
    }

    public async Task ChangeOwnPasswordAsync(string? current, string next, Guid? keepSession = null, CancellationToken ct = default)
    {
        var account = await OwnRowAsync(ct);
        if (account.PasswordHash is not null && !PasswordHasher.Verify(current ?? string.Empty, account.PasswordHash))
        {
            throw new BizException("wrong_password", "account.Error.WrongPassword") { Field = "Current" };
        }

        CheckPassword(next, account.Email, "New");
        await ChangePasswordAsync(account, next, keepSession, ct);
    }

    /// <summary>Sets the theme of the actor's own account (the theme button); nothing for nobody.</summary>
    public async Task SetOwnThemeAsync(string? theme, CancellationToken ct = default)
    {
        if (host.Actor.PersonId is not { } personId || await db.Account.FirstOrDefaultAsync(a => a.Id == personId, ct) is not { } account)
        {
            return;
        }

        account.Theme = AccountThemes.Normalize(theme);
        await db.SaveChangesAsync(ct);
        cache.InvalidateUser(account.Id);
    }

    // ------------------------------------------------------------------------------------------------------------- for the setup

    /// <summary>
    /// Creates an account with a password and a role as the actor (an administrator or the system): the setup, the headless start and the demo.
    /// </summary>
    internal async Task<AccountDto> CreateWithPasswordAsync(AccountInput input, string password, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireAdmin();
        var account = new Account { Language = BizLanguages.Default, TimeZone = DefaultTimeZone };
        await ApplyAsync(account, input, ct);
        CheckPassword(password, account.Email, "Password");
        account.PasswordHash = PasswordHasher.Hash(password);
        account.PasswordChangedDate = Now;
        await CreateRowAsync(account, ct);
        return await DtoAsync(account, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- rules

    internal static BizException Forbidden() => new("forbidden", "account.Error.Forbidden");

    internal static BizException NotFound() => new("not_found", "account.Error.NotFound");

    private void RequireAdmin()
    {
        if (!host.Actor.IsAdmin)
        {
            throw Forbidden();
        }
    }

    private async Task<Account> LoadAsync(Guid appId, CancellationToken ct) =>
        await db.Account.Include(a => a.Totp).FirstOrDefaultAsync(a => a.AppId == appId, ct) ?? throw NotFound();

    private async Task<Account> OwnRowAsync(CancellationToken ct)
    {
        var personId = host.Actor.PersonId ?? throw Forbidden();
        return await db.Account.Include(a => a.Totp).FirstOrDefaultAsync(a => a.Id == personId, ct) ?? throw Forbidden();
    }

    private async Task ApplyAsync(Account account, AccountInput input, CancellationToken ct)
    {
        account.DisplayName = Name(input.Name);
        var email = EmailAddress.Normalize(input.Email);
        if (email.Length == 0)
        {
            throw new BizException("required", "account.Error.EmailRequired") { Field = "Email" };
        }

        if (email.Length > EmailAddress.MaxLength)
        {
            throw new BizException("too_long", "account.Error.TooLong", EmailAddress.MaxLength) { Field = "Email" };
        }

        if (!EmailAddress.IsValid(email))
        {
            throw new BizException("invalid", "account.Error.EmailInvalid") { Field = "Email" };
        }

        if (await db.Account.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(a => a.Email == email && a.Id != account.Id, ct))
        {
            throw new BizException("taken", "account.Error.EmailTaken") { Field = "Email" };
        }

        if (!Enum.IsDefined(input.Role))
        {
            throw new BizException("invalid", "account.Error.RoleInvalid") { Field = "Role" };
        }

        account.Email = email;
        account.Role = input.Role;
        account.IsActive = input.IsActive;
        account.Language = Language(input.Language ?? account.Language);
        account.TimeZone = Zone(input.TimeZone ?? account.TimeZone);
    }

    private static string Name(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new BizException("required", "account.Error.NameRequired") { Field = "Name" };
        }

        return trimmed.Length > Account.NameLength
            ? throw new BizException("too_long", "account.Error.TooLong", Account.NameLength) { Field = "Name" }
            : trimmed;
    }

    private static string Language(string language) =>
        BizLanguages.IsSupported(language) ? language.ToLowerInvariant() : throw new BizException("invalid", "account.Error.LanguageInvalid") { Field = "Language" };

    private static string Zone(string zone)
    {
        var trimmed = zone.Trim();
        return trimmed.Length is > 0 and <= Account.TimeZoneLength && TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out _)
            ? trimmed
            : throw new BizException("invalid", "account.Error.TimeZoneInvalid") { Field = "TimeZone" };
    }

    private static void CheckPassword(string? password, string email, string field)
    {
        if (PasswordRules.Check(password, email) is { } problem)
        {
            throw new BizException("weak_password", problem, PasswordRules.MinLength) { Field = field };
        }
    }

    /// <summary>The last active administrator stays an active administrator (nobody could manage the installation any more).</summary>
    private async Task GuardLastAdministratorAsync(Account account, AccountRole role, bool active, CancellationToken ct)
    {
        if (account is { Role: AccountRole.Admin, IsActive: true }
            && (role != AccountRole.Admin || !active)
            && !await db.Account.AnyAsync(a => a.Id != account.Id && a.Role == AccountRole.Admin && a.IsActive, ct))
        {
            throw new BizException("last_admin", "account.Error.LastAdmin") { Field = role != AccountRole.Admin ? "Role" : "IsActive" };
        }
    }

    private async Task CreateRowAsync(Account account, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Account.Add(account);
        await db.SaveChangesAsync(ct);
        db.Publish(AccountEvents.Created, AccountEvents.Version, Event(account));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task SaveChangedAsync(Account account, bool wasActive, CancellationToken ct)
    {
        var deactivated = wasActive && !account.IsActive;
        if (deactivated)
        {
            db.Publish(AccountEvents.Deactivated, AccountEvents.Version, Event(account));
        }

        await db.SaveChangesAsync(ct);
        cache.InvalidateUser(account.Id);
        if (deactivated)
        {
            await signIn.EndAllSessionsAsync(account.Id, null, ct);
        }
    }

    /// <summary>A new password: every other session ends (whoever knew the old one is out), the lock is lifted, the audit log says so.</summary>
    private async Task ChangePasswordAsync(Account account, string password, Guid? keepSession, CancellationToken ct)
    {
        account.PasswordHash = PasswordHasher.Hash(password);
        account.PasswordChangedDate = Now;
        account.FailedSignIns = 0;
        account.LockoutEndDate = null;
        await db.SaveChangesAsync(ct);
        await signIn.EndAllSessionsAsync(account.Id, keepSession, ct);
        await audit.WriteAsync("account.password-changed", SignInService.Record(account), account.Email, ct);
    }

    private async Task<AccountDto> DtoAsync(Account account, CancellationToken ct)
    {
        IReadOnlyList<Guid> companies = [];
        if (host.Actor.IsAdmin || host.Actor.PersonId == account.Id)
        {
            companies = [.. (await members.ChoicesAsync(account.Id, isAdmin: false, ct)).Select(c => c.Id)];
        }

        var invited = account.PasswordHash is null
            && await db.AccountLink.AnyAsync(l => l.AccountId == account.Id && l.Purpose == AccountLinkPurpose.Invitation && l.UsedAt == null, ct);
        return new AccountDto
        {
            IsInvited = invited,
            Id = account.AppId,
            PersonId = account.Id,
            Name = account.DisplayName,
            Email = account.Email,
            Role = account.Role,
            IsActive = account.IsActive,
            Language = account.Language,
            TimeZone = account.TimeZone,
            Theme = account.Theme,
            HasPassword = account.PasswordHash is not null,
            HasSecondStep = account.Totp is { IsConfirmed: true },
            FailedSignIns = account.FailedSignIns,
            LockedUntil = account.LockoutEndDate > Now ? account.LockoutEndDate : null,
            LastSignInDate = account.LastSignInDate,
            CompanyIds = companies,
            IdentitySubject = account.IdentitySubject,
            IdentityLinkedAt = account.IdentityLinkedAt,
            Revision = account.Revision,
        };
    }

    private static PersonDto Person(Account a) => new(a.Id, a.AppId, a.DisplayName, a.Email, a.IsActive, a.Role == AccountRole.Admin);

    private static AccountEvent Event(Account a) => new(a.AppId, a.Id, a.Email, a.Role);
}
