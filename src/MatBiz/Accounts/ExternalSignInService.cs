using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Accounts.Security;
using MatBiz.Host.Data;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Accounts;

/// <summary>
/// The sign-in through an identity provider (C-02, MatIdentity), beside <see cref="Kernel.Accounts.IAccounts"/>: which account a person of the provider
/// is, linking and unlinking an account, the sessions it opens and ends. It knows no MatPlatform type; the host's edge
/// (<c>MatBizIdentityUsers</c>) translates. The provider checked the person (and its second factor), so its sessions start without the local
/// second step.
/// </summary>
public interface IExternalSignIn
{
    /// <summary>
    /// The account of <paramref name="person"/>: the one linked to its subject (the role claim applied); else, when an unlinked, active account has its
    /// address, <see cref="ExternalSignInResult.LinkRequired"/>; else a new account without a password (the role of the claim, else "user"), a member of
    /// the one company when there is exactly one. Refused: no subject, no address, an account switched off, deleted or linked to another subject.
    /// </summary>
    Task<ExternalSignInResult> ResolveAsync(ExternalPerson person, CancellationToken ct = default);

    /// <summary>
    /// Links the account <paramref name="accountId"/> to the subject of <paramref name="person"/> (after a confirmed address or the account's
    /// password) and applies the role claim; <c>account.linked</c> in the audit log. Refused when the account is switched off, deleted, has another
    /// address or is linked already, or when another account has the subject.
    /// </summary>
    Task<ExternalSignInResult> LinkAsync(Guid accountId, ExternalPerson person, CancellationToken ct = default);

    /// <summary>Lifts the link of an account (only an administrator, only for an account with a local password); <c>account.unlinked</c> in the audit log.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>no_password</c>.</exception>
    Task UnlinkAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>Opens a session for <paramref name="personId"/> that came through the provider (without the local second step) and returns its token.</summary>
    Task<Guid> StartSessionAsync(long personId, ExternalSession session, CancellationToken ct = default);

    /// <summary>
    /// The provider signed a person out (back-channel logout): with <paramref name="sessionId"/> the sessions started with that <c>sid</c>, with the
    /// subject alone every session of the linked account. Unknown values end nothing. Returns how many sessions ended.
    /// </summary>
    Task<int> EndSessionsAsync(string? subject, string? sessionId, CancellationToken ct = default);
}

/// <summary>What a session through the provider keeps, and where it comes from.</summary>
/// <param name="IdToken">The ID token (kept protected, for the sign-out at the provider).</param>
/// <param name="SessionId">The claim <c>sid</c>.</param>
/// <param name="IpAddress">The address of the browser.</param>
/// <param name="UserAgent">What the browser says it is.</param>
public sealed record ExternalSession(string? IdToken, string? SessionId, string? IpAddress, string? UserAgent);

/// <summary>Keeps the ID token of a session protected with data protection: the database never holds it in the clear.</summary>
internal sealed class IdTokenProtector(IDataProtectionProvider provider)
{
    /// <summary>The purpose of the protector.</summary>
    public const string Purpose = "MatBiz.Accounts.IdToken.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string? Protect(string? token) => string.IsNullOrEmpty(token) ? null : _protector.Protect(token);

    /// <summary>The token, or null when there is none or it cannot be read (the keys changed).</summary>
    public string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return null;
        }

        try
        {
            return _protector.Unprotect(stored);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }
}

/// <summary>The accounts of the standalone MatBiz behind <see cref="IExternalSignIn"/> (C-02).</summary>
internal sealed class ExternalSignInService(
    HostDbContext db,
    IBizHost host,
    SignInService signIn,
    SessionCache cache,
    CompanyMemberService members,
    IAuditLog audit,
    RightsCache rights) : IExternalSignIn
{
    private DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    public async Task<ExternalSignInResult> ResolveAsync(ExternalPerson person, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var subject = person.Subject?.Trim();
        if (string.IsNullOrEmpty(subject))
        {
            return ExternalSignInResult.Refused(ExternalSignInReasons.NoSubject);
        }

        // deleted accounts too: the subject stays with its account, a deleted account does not come back by it
        var linked = await AllAccounts().FirstOrDefaultAsync(a => a.IdentitySubject == subject, ct);
        if (linked is not null)
        {
            if (Unusable(linked) is { } reason)
            {
                return ExternalSignInResult.Refused(reason);
            }

            using (host.RunAs(SignInService.PersonActor(linked)))
            {
                await ApplyRoleAsync(linked, person, ct);
                await db.SaveChangesAsync(ct);
            }

            Forget(linked.Id);
            return ExternalSignInResult.SignedIn(Person(linked));
        }

        // an account is an address: without one nobody gets an account
        var email = EmailAddress.Normalize(person.Email);
        if (email.Length == 0)
        {
            return ExternalSignInResult.Refused(ExternalSignInReasons.NoEmail);
        }

        var match = await AllAccounts().Where(a => a.Email == email).OrderByDescending(a => a.UpdateState).FirstOrDefaultAsync(ct);
        if (match is not null)
        {
            return Unusable(match) is { } reason ? ExternalSignInResult.Refused(reason)
                : match.IdentitySubject is not null ? ExternalSignInResult.Refused(ExternalSignInReasons.LinkedElsewhere)
                : ExternalSignInResult.LinkRequired(match.AppId);
        }

        if (!EmailAddress.IsValid(email))
        {
            return ExternalSignInResult.Refused(ExternalSignInReasons.InvalidEmail);
        }

        var name = new[] { person.Name, person.PreferredUserName, email[..email.IndexOf('@', StringComparison.Ordinal)] }
            .First(n => !string.IsNullOrWhiteSpace(n))!.Trim();
        var account = new Account
        {
            Email = email,
            DisplayName = name.Length <= Account.NameLength ? name : name[..Account.NameLength],
            Role = person.AccountRole ?? AccountRole.User,
            Language = BizLanguages.Default,
            TimeZone = AccountService.DefaultTimeZone,
            IdentitySubject = subject,
            IdentityLinkedAt = Now,
        };

        using (host.RunAs(BizActor.System(companyId: null)))
        {
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                db.Account.Add(account);
                await db.SaveChangesAsync(ct);
                db.Publish(AccountEvents.Created, AccountEvents.Version, new AccountEvent(account.AppId, account.Id, account.Email, account.Role));
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }

            // K-02: with exactly one company the person becomes its member with the default role, with several none (a hint page)
            await members.JoinNewPersonAsync(account.Id, ct);
        }

        Forget(account.Id);
        return ExternalSignInResult.Created(Person(account));
    }

    public async Task<ExternalSignInResult> LinkAsync(Guid accountId, ExternalPerson person, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var subject = person.Subject?.Trim();
        if (string.IsNullOrEmpty(subject))
        {
            return ExternalSignInResult.Refused(ExternalSignInReasons.NoSubject);
        }

        var account = await AllAccounts().FirstOrDefaultAsync(a => a.AppId == accountId, ct);
        if (account is null)
        {
            return ExternalSignInResult.Refused(ExternalSignInReasons.Deleted);
        }

        if (Unusable(account) is { } reason)
        {
            return ExternalSignInResult.Refused(reason);
        }

        // still unlinked, the subject still free, and still the address that matched
        if (account.IdentitySubject is not null || await AllAccounts().AnyAsync(a => a.IdentitySubject == subject, ct))
        {
            return ExternalSignInResult.Refused(ExternalSignInReasons.LinkedElsewhere);
        }

        if (account.Email != EmailAddress.Normalize(person.Email))
        {
            return ExternalSignInResult.Refused(ExternalSignInReasons.InvalidEmail);
        }

        using (host.RunAs(SignInService.PersonActor(account)))
        {
            account.IdentitySubject = subject;
            account.IdentityLinkedAt = Now;
            await ApplyRoleAsync(account, person, ct);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("account.linked", SignInService.Record(account), account.Email, ct);
        }

        Forget(account.Id);
        return ExternalSignInResult.SignedIn(Person(account));
    }

    public async Task UnlinkAsync(Guid accountId, CancellationToken ct = default)
    {
        if (!host.Actor.IsAdmin)
        {
            throw AccountService.Forbidden();
        }

        var account = await db.Account.FirstOrDefaultAsync(a => a.AppId == accountId, ct) ?? throw AccountService.NotFound();
        if (account.IdentitySubject is null)
        {
            return;
        }

        // an account without a local password could not sign in at all any more
        if (account.PasswordHash is null)
        {
            throw new BizException("no_password", "identity.Error.NoPassword");
        }

        account.IdentitySubject = null;
        account.IdentityLinkedAt = null;
        await db.SaveChangesAsync(ct);
        Forget(account.Id);
        await audit.WriteAsync("account.unlinked", SignInService.Record(account), account.Email, ct);
    }

    public Task<Guid> StartSessionAsync(long personId, ExternalSession session, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        return signIn.StartSessionAsync(personId, new SessionOrigin(session.IpAddress, session.UserAgent), new SessionIdentity(session.IdToken, session.SessionId), ct);
    }

    public async Task<int> EndSessionsAsync(string? subject, string? sessionId, CancellationToken ct = default)
    {
        subject = string.IsNullOrWhiteSpace(subject) ? null : subject.Trim();
        sessionId = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim();
        var accountId = subject is null ? null
            : await AllAccounts().Where(a => a.IdentitySubject == subject).Select(a => (long?)a.Id).FirstOrDefaultAsync(ct);

        if (sessionId is null)
        {
            if (accountId is not { } id)
            {
                return 0;
            }

            var ended = await signIn.EndAllSessionsAsync(id, null, ct);
            Forget(id);
            return ended;
        }

        // a token with a subject the app does not know ends nothing, even with a sid
        if (subject is not null && accountId is null)
        {
            return 0;
        }

        var now = Now;
        var sessions = await db.AccountSession
            .Where(s => s.IdentitySessionId == sessionId && s.RevokedDate == null && (accountId == null || s.AccountId == accountId))
            .ToListAsync(ct);
        foreach (var session in sessions)
        {
            session.RevokedDate = now;
        }

        await db.SaveChangesAsync(ct);
        foreach (var person in sessions.Select(s => s.AccountId).Distinct())
        {
            Forget(person);
        }

        return sessions.Count;
    }

    /// <summary>
    /// Every kept answer about the person is stale: its session (<see cref="SessionCache"/>) and its rights (K-04: MatIdentity may have changed
    /// role, rights or quotas; never keep rights past a sign-in or a sign-out through MatIdentity).
    /// </summary>
    private void Forget(long personId)
    {
        cache.InvalidateUser(personId);
        rights.Forget(personId);
    }

    private IQueryable<Account> AllAccounts() => db.Account.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]);

    private static string? Unusable(Account account) =>
        account.UpdateState == UpdateState.Deleted ? ExternalSignInReasons.Deleted
        : !account.IsActive ? ExternalSignInReasons.Inactive
        : null;

    /// <summary>The claim wins at every sign-in, except that it never takes the role from the last active administrator.</summary>
    private async Task ApplyRoleAsync(Account account, ExternalPerson person, CancellationToken ct)
    {
        if (person.AccountRole is not { } role || role == account.Role)
        {
            return;
        }

        if (account is { Role: AccountRole.Admin, IsActive: true }
            && !await db.Account.AnyAsync(a => a.Id != account.Id && a.Role == AccountRole.Admin && a.IsActive, ct))
        {
            return;
        }

        account.Role = role;
    }

    private static PersonDto Person(Account a) => new(a.Id, a.AppId, a.DisplayName, a.Email, a.IsActive, a.Role == AccountRole.Admin);
}
