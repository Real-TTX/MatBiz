using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Records;
using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Accounts.Security;
using MatBiz.Host.Data;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Accounts;

/// <summary>What the password of a sign-in found.</summary>
internal enum SignInOutcome
{
    /// <summary>Address and password are right and nothing else is needed.</summary>
    Success,

    /// <summary>Address and password are right; the code of the second step is still needed.</summary>
    SecondFactor,

    /// <summary>The address or the password is wrong (which of them is never said).</summary>
    Invalid,

    /// <summary>Too many wrong passwords or codes in a row: locked for a while.</summary>
    LockedOut,

    /// <summary>The account is switched off.</summary>
    Inactive,
}

/// <summary>The answer of <see cref="SignInService.CheckPasswordAsync"/>.</summary>
/// <param name="Outcome">What was found.</param>
/// <param name="PersonId">The person for <see cref="SignInOutcome.Success"/> and <see cref="SignInOutcome.SecondFactor"/>.</param>
/// <param name="LockedUntil">Until when the account is locked.</param>
internal sealed record SignInResult(SignInOutcome Outcome, long? PersonId = null, DateTime? LockedUntil = null);

/// <summary>Where a sign-in comes from, as the edge of the host read it from the request.</summary>
/// <param name="IpAddress">The address of the browser.</param>
/// <param name="UserAgent">What the browser says it is.</param>
internal sealed record SessionOrigin(string? IpAddress, string? UserAgent);

/// <summary>What a session that came through MatIdentity keeps (C-02).</summary>
/// <param name="IdToken">The ID token in the clear; it is stored protected (<see cref="IdTokenProtector"/>).</param>
/// <param name="SessionId">The claim <c>sid</c>.</param>
internal sealed record SessionIdentity(string? IdToken, string? SessionId);

/// <summary>
/// The password, the lock and the sessions (port of generation 2, without the request: the edge passes a <see cref="SessionOrigin"/>). A session
/// is a row of <see cref="AccountSession"/>; the cookie only names its token.
/// <b>Only the sign-in pages decide that the second step happened</b>: <see cref="StartSessionAsync"/> does not check it, and every new way to a
/// session (MatIdentity in C-02, devices in K-16) decides for itself whether it asks for one.
/// </summary>
internal sealed class SignInService(HostDbContext db, IBizHost host, SessionCache cache, TotpSecrets secrets, IdTokenProtector idTokens, IAuditLog audit)
{
    /// <summary>Wrong passwords or codes in a row that lock an account.</summary>
    public const int MaxFailures = 5;

    /// <summary>How long a lock lasts.</summary>
    public static readonly TimeSpan LockoutTime = TimeSpan.FromMinutes(15);

    /// <summary>Sessions that ended this long ago are removed by <see cref="CleanUpAsync"/>.</summary>
    public static readonly TimeSpan KeepEnded = TimeSpan.FromDays(30);

    /// <summary>The hash a sign-in of an unknown address is compared with: it costs as much time as a wrong password.</summary>
    private static readonly string BlindHash = PasswordHasher.Hash("no account has this password");

    private DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Checks address and password. An unknown address, an account without a password and a wrong password all answer
    /// <see cref="SignInOutcome.Invalid"/> after the same work; a wrong password counts towards the lock. A hash of a lower cost is made anew.
    /// </summary>
    public async Task<SignInResult> CheckPasswordAsync(string? email, string? password, CancellationToken ct = default)
    {
        var normalized = EmailAddress.Normalize(email);
        var account = normalized.Length == 0 ? null : await db.Account.Include(a => a.Totp).FirstOrDefaultAsync(a => a.Email == normalized, ct);
        if (account?.PasswordHash is null)
        {
            PasswordHasher.Verify(password ?? string.Empty, BlindHash);
            return new SignInResult(SignInOutcome.Invalid);
        }

        if (account.LockoutEndDate > Now)
        {
            PasswordHasher.Verify(password ?? string.Empty, BlindHash);
            return new SignInResult(SignInOutcome.LockedOut, LockedUntil: account.LockoutEndDate);
        }

        if (!PasswordHasher.Verify(password ?? string.Empty, account.PasswordHash))
        {
            await RegisterFailureAsync(account, ct);
            return account.LockoutEndDate > Now
                ? new SignInResult(SignInOutcome.LockedOut, LockedUntil: account.LockoutEndDate)
                : new SignInResult(SignInOutcome.Invalid);
        }

        if (!account.IsActive)
        {
            return new SignInResult(SignInOutcome.Inactive);
        }

        if (PasswordHasher.NeedsRehash(account.PasswordHash))
        {
            account.PasswordHash = PasswordHasher.Hash(password!);
            await db.SaveChangesAsync(ct);
        }

        return new SignInResult(account.Totp is { IsConfirmed: true } ? SignInOutcome.SecondFactor : SignInOutcome.Success, account.Id);
    }

    /// <summary>
    /// Checks the code of the authenticator app or a recovery code of <paramref name="personId"/> (between password and session). A wrong code
    /// counts towards the lock like a wrong password; a locked or switched-off account always answers false.
    /// </summary>
    public async Task<bool> VerifySecondFactorAsync(long personId, string? code, CancellationToken ct = default)
    {
        var account = await db.Account.Include(a => a.Totp).ThenInclude(t => t!.RecoveryCodes).FirstOrDefaultAsync(a => a.Id == personId, ct);
        if (account is not { IsActive: true, Totp.IsConfirmed: true } || account.LockoutEndDate > Now)
        {
            return false;
        }

        var totp = account.Totp!;
        var step = Totp.Verify(secrets.Unprotect(totp.Secret), code, host.Clock.GetUtcNow(), totp.LastUsedStep);
        if (step is not null)
        {
            totp.LastUsedStep = step.Value;
            await db.SaveChangesAsync(ct);
            return true;
        }

        var hash = PasswordHasher.HashToken(RecoveryCodes.Normalize(code), RecoveryCodes.Context(account.Id));
        if (totp.RecoveryCodes.FirstOrDefault(r => r.UsedDate is null && r.CodeHash == hash) is { } recovery)
        {
            recovery.UsedDate = Now;
            await db.SaveChangesAsync(ct);
            return true;
        }

        await RegisterFailureAsync(account, ct);
        return false;
    }

    /// <summary>Whether the account of <paramref name="personId"/> is locked now.</summary>
    public async Task<bool> IsLockedOutAsync(long personId, CancellationToken ct = default)
    {
        var now = Now;
        return await db.Account.AnyAsync(a => a.Id == personId && a.LockoutEndDate > now, ct);
    }

    /// <summary>
    /// Opens a session for <paramref name="personId"/> for the days of the rules (<see cref="SecurityPolicy"/>) and returns its token. The wrong
    /// tries count from zero again; the audit log says <c>account.signed-in</c>. It does not check a second step (see the class).
    /// </summary>
    /// <exception cref="InvalidOperationException">The account does not exist or is switched off.</exception>
    public Task<Guid> StartSessionAsync(long personId, SessionOrigin origin, CancellationToken ct = default) =>
        StartSessionAsync(personId, origin, null, ct);

    /// <summary>
    /// <see cref="StartSessionAsync(long, SessionOrigin, CancellationToken)"/> for a session that came through MatIdentity (C-02): it keeps the
    /// protected ID token and the <c>sid</c>, and the audit log says <c>signin.matidentity</c>.
    /// </summary>
    public async Task<Guid> StartSessionAsync(long personId, SessionOrigin origin, SessionIdentity? identity, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(origin);
        var account = await db.Account.FirstOrDefaultAsync(a => a.Id == personId && a.IsActive, ct)
            ?? throw new InvalidOperationException("No active account " + personId);
        var days = await db.SecurityPolicy.AsNoTracking().Select(p => (int?)p.SessionDays).FirstOrDefaultAsync(ct) ?? SecurityPolicyDto.DefaultSessionDays;
        var now = Now;
        var session = new AccountSession
        {
            Token = Guid.NewGuid(),
            AccountId = account.Id,
            ExpiresDate = now.AddDays(Math.Clamp(days, SecurityPolicyDto.MinSessionDays, SecurityPolicyDto.MaxSessionDays)),
            LastSeenDate = now,
            IpAddress = Cut(origin.IpAddress, 64),
            UserAgent = Cut(origin.UserAgent, AccountSession.UserAgentLength),
            IdentitySessionId = Cut(identity?.SessionId, Account.IdentitySubjectLength),
            IdToken = idTokens.Protect(identity?.IdToken),
        };

        using (host.RunAs(PersonActor(account)))
        {
            db.AccountSession.Add(session);
            account.LastSignInDate = now;
            account.FailedSignIns = 0;
            account.LockoutEndDate = null;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(identity is null ? "account.signed-in" : "signin.matidentity", Record(account), account.Email, ct);
        }

        cache.InvalidateUser(account.Id);
        return session.Token;
    }

    /// <summary>The session of <paramref name="token"/> while it is valid (not ended, not expired, the account active); null otherwise.</summary>
    public async Task<SessionSnapshot?> ValidateAsync(Guid token, CancellationToken ct = default)
    {
        if (cache.TryGet(token, out var cached))
        {
            return cached;
        }

        var (_, all) = cache.Mark(null);
        var now = Now;
        var row = await db.AccountSession.AsNoTracking()
            .Where(s => s.Token == token && s.RevokedDate == null && s.ExpiresDate > now && s.Account!.IsActive)
            .Select(s => new
            {
                s.Id,
                s.ExpiresDate,
                s.LastSeenDate,
                s.Account!.AppId,
                PersonId = s.AccountId,
                s.Account.DisplayName,
                s.Account.Email,
                s.Account.Role,
                s.Account.Language,
                s.Account.TimeZone,
                s.Account.Theme,
                HasTotp = s.Account.Totp != null && s.Account.Totp.IsConfirmed,
                ViaIdentity = s.IdToken != null || s.IdentitySessionId != null,
            })
            .FirstOrDefaultAsync(ct);

        SessionSnapshot? snapshot = null;
        long epoch = 0;
        if (row is not null)
        {
            epoch = cache.EpochOf(row.PersonId);
            var policy = await db.SecurityPolicy.AsNoTracking().Select(p => (SecondStepPolicy?)p.RequireTotp).FirstOrDefaultAsync(ct) ?? SecondStepPolicy.Off;
            var isAdmin = row.Role == AccountRole.Admin;
            // MatIdentity checked the person and its second factor: its sessions are not sent to set up a local one (C-02)
            var must = !row.ViaIdentity && !row.HasTotp && (policy == SecondStepPolicy.All || (policy == SecondStepPolicy.Admins && isAdmin));
            snapshot = new SessionSnapshot(token, row.PersonId, row.AppId, row.DisplayName, row.Email, isAdmin, row.Language, row.TimeZone, row.Theme, row.HasTotp, must, row.ExpiresDate, row.ViaIdentity);

            // when it was last seen, at most once in five minutes
            if (now - row.LastSeenDate > TimeSpan.FromMinutes(5))
            {
                await db.AccountSession.Where(s => s.Id == row.Id)
                    .ExecuteUpdateAsync(u => u.SetProperty(s => s.LastSeenDate, now).SetProperty(s => s.Revision, s => s.Revision + 1), ct);
            }
        }

        cache.Set(token, snapshot, epoch, all);
        return snapshot;
    }

    /// <summary>The ID token of MatIdentity the session of <paramref name="token"/> keeps (for the sign-out there); null for none.</summary>
    public async Task<string?> IdTokenOfAsync(Guid token, CancellationToken ct = default) =>
        idTokens.Unprotect(await db.AccountSession.AsNoTracking().Where(s => s.Token == token).Select(s => s.IdToken).FirstOrDefaultAsync(ct));

    /// <summary>Ends the session of <paramref name="token"/>: the row is marked, so a kept copy of the cookie is worthless.</summary>
    public async Task EndSessionAsync(Guid token, CancellationToken ct = default)
    {
        var session = await db.AccountSession.FirstOrDefaultAsync(s => s.Token == token && s.RevokedDate == null, ct);
        if (session is null)
        {
            return;
        }

        session.RevokedDate = Now;
        await db.SaveChangesAsync(ct);
        cache.InvalidateUser(session.AccountId);
    }

    /// <summary>Ends every session of <paramref name="personId"/> but <paramref name="exceptToken"/> (a new password, an account switched off).</summary>
    /// <returns>How many sessions ended.</returns>
    public async Task<int> EndAllSessionsAsync(long personId, Guid? exceptToken = null, CancellationToken ct = default)
    {
        var now = Now;
        var sessions = await db.AccountSession.Where(s => s.AccountId == personId && s.RevokedDate == null && s.ExpiresDate > now).ToListAsync(ct);
        var ended = 0;
        foreach (var session in sessions.Where(s => s.Token != exceptToken))
        {
            session.RevokedDate = now;
            ended++;
        }

        await db.SaveChangesAsync(ct);
        cache.InvalidateUser(personId);
        return ended;
    }

    /// <summary>Removes the sessions that expired or ended more than 30 days ago; returns how many.</summary>
    public async Task<int> CleanUpAsync(CancellationToken ct = default)
    {
        var before = Now - KeepEnded;
        return await db.AccountSession.Where(s => s.ExpiresDate < before || s.RevokedDate < before).ExecuteDeleteAsync(ct);
    }

    /// <summary>Counts a wrong password or code; the fifth in a row locks the account for 15 minutes (<c>account.locked</c> in the audit log).</summary>
    private async Task RegisterFailureAsync(Account account, CancellationToken ct)
    {
        account.FailedSignIns++;
        var locked = account.FailedSignIns >= MaxFailures;
        if (locked)
        {
            account.LockoutEndDate = Now + LockoutTime;
            account.FailedSignIns = 0;
        }

        await db.SaveChangesAsync(ct);
        if (locked)
        {
            await audit.WriteAsync("account.locked", Record(account), account.Email, ct);
        }
    }

    /// <summary>The account as the actor of what it does itself (its sign-in in the audit log).</summary>
    internal static BizActor PersonActor(Account account) => BizActor.Nobody with
    {
        PersonId = account.Id,
        DisplayName = account.DisplayName,
        IsAdmin = account.Role == AccountRole.Admin,
        Language = account.Language,
        TimeZone = account.TimeZone,
    };

    /// <summary>The account as a record of the audit log.</summary>
    internal static RecordRef Record(Account account) => new(AccountService.RecordType, account.AppId);

    private static string? Cut(string? value, int max) => string.IsNullOrEmpty(value) ? null : value.Length <= max ? value : value[..max];
}
