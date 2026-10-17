using MatBiz.Core.Security;
using MatBiz.Sdk.Security;
using MatBiz.Web.Platform;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Services.Auth;

/// <summary>A person signed in by MatIdentity, as far as the local user needs it (the claims <c>sub</c>, <c>email</c>, <c>name</c>, <c>preferred_username</c>, <c>role</c>).</summary>
public sealed record ExternalIdentity(string Subject, string? Email, string? Name, string? PreferredUserName, string? Role);

/// <summary>What <see cref="UserService.SignInExternalAsync"/> found: the user to sign in, or the account that has to prove itself first, or a refusal.</summary>
public sealed record ExternalSignIn(User? User, long? LinkUserId, string? Error)
{
    public static ExternalSignIn Refused(string error) => new(null, null, error);
}

/// <summary>Creating users and changing their passwords: the one place that knows the rules (unique address, password length).</summary>
public sealed class UserService(PlatformDbContext db, SignInService signIn, SessionCache cache, TimeProvider clock, IAuditLog audit)
{
    public const int MinPasswordLength = 10;

    /// <summary>Null when the password is acceptable, otherwise what is wrong with it.</summary>
    public static string? CheckPassword(string? password, string? email = null)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
        {
            return $"Das Passwort braucht mindestens {MinPasswordLength} Zeichen.";
        }

        if (email is not null && password.Equals(email, StringComparison.OrdinalIgnoreCase))
        {
            return "Das Passwort darf nicht die E-Mail-Adresse sein.";
        }

        return null;
    }

    public async Task<bool> EmailTakenAsync(string email, long? exceptUserId = null, CancellationToken ct = default)
    {
        var normalized = SignInService.NormalizeEmail(email);
        return await db.User.AnyAsync(u => u.Email == normalized && u.Id != exceptUserId, ct);
    }

    /// <summary>Creates a user.</summary>
    public async Task<User> CreateAsync(string email, string displayName, PlatformRole role, string password, CancellationToken ct = default)
    {
        var normalized = SignInService.NormalizeEmail(email);
        if (await EmailTakenAsync(normalized, null, ct))
        {
            throw new InvalidOperationException("Diese E-Mail-Adresse gehört schon zu einem Konto.");
        }

        var user = new User
        {
            Email = normalized,
            DisplayName = displayName.Trim(),
            Role = role,
            PasswordHash = PasswordHasher.Hash(password),
            PasswordChangedDate = clock.GetUtcNow().UtcDateTime,
        };
        db.User.Add(user);
        await db.SaveChangesAsync(ct);
        PlatformEvents.UserCreated(db, user);
        await db.SaveChangesAsync(ct);
        return user;
    }

    /// <summary>Sets a new password and ends every other session of the user: whoever knew the old password is out.</summary>
    public async Task ChangePasswordAsync(User user, string newPassword, Guid? keepSession = null, CancellationToken ct = default)
    {
        user.PasswordHash = PasswordHasher.Hash(newPassword);
        user.PasswordChangedDate = clock.GetUtcNow().UtcDateTime;
        user.FailedLogins = 0;
        user.LockoutEndDate = null;
        await db.SaveChangesAsync(ct);
        await signIn.EndAllSessionsAsync(user.Id, keepSession, ct);
    }

    /// <summary>
    /// The local user of a person MatIdentity signed in (docs/ARCHITECTURE.md, MatDesign docs/PLATFORM.md "Sign-in with MatIdentity"): found by the subject, else
    /// a new user. An account with the same address is <b>not</b> linked (the address proves nothing): the answer names it (<see cref="ExternalSignIn.LinkUserId"/>)
    /// and it is linked only after its own password (<see cref="LinkExternalAsync"/>). A match that is deleted, switched off, linked to another subject or
    /// without a password is refused, and so is a deleted or switched-off user of the subject.
    /// </summary>
    public async Task<ExternalSignIn> SignInExternalAsync(ExternalIdentity identity, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (string.IsNullOrWhiteSpace(identity.Subject))
        {
            return ExternalSignIn.Refused("MatIdentity hat keine Kennung (sub) geliefert.");
        }

        var subject = identity.Subject.Trim();
        // Deleted users too: the subject stays with its account (and its unique index), a deleted account does not come back by it.
        var user = await db.User.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.ExternalSubject == subject, ct);
        if (user is not null)
        {
            if (user.UpdateState == UpdateState.Deleted || !user.IsActive)
            {
                return ExternalSignIn.Refused(DisabledMessage);
            }

            await ApplyExternalRoleAsync(user, identity.Role, ct);
            await db.SaveChangesAsync(ct);
            cache.InvalidateUser(user.Id);
            return new ExternalSignIn(user, null, null);
        }

        var email = SignInService.NormalizeEmail(identity.Email);
        if (email.Length > 0)
        {
            var match = await db.User.IgnoreQueryFilters().Where(u => u.Email == email).OrderByDescending(u => u.UpdateState).FirstOrDefaultAsync(ct);
            if (match is not null)
            {
                if (match.UpdateState == UpdateState.Deleted || !match.IsActive || match.ExternalSubject is not null || match.PasswordHash is null)
                {
                    return ExternalSignIn.Refused("Zu dieser E-Mail-Adresse gibt es hier ein Konto, das nicht verbunden werden kann.");
                }

                // Not linked by the address alone: the person proves the account with its password first.
                return new ExternalSignIn(null, match.Id, null);
            }
        }

        var name = FirstNonEmpty(identity.Name, identity.PreferredUserName, email) ?? "MatIdentity";
        var created = new User
        {
            // The sign-in name has to be unique; without an address the subject makes one (nobody signs in locally with it: there is no password).
            Email = email.Length > 0 ? email : Truncate(SignInService.NormalizeEmail(subject + "@matidentity"), 200),
            DisplayName = Truncate(name.Trim(), 200),
            Role = RoleOf(identity.Role) ?? PlatformRole.User,
            ExternalSubject = subject,
        };
        db.User.Add(created);
        await db.SaveChangesAsync(ct);
        PlatformEvents.UserCreated(db, created);
        await db.SaveChangesAsync(ct);
        return new ExternalSignIn(created, null, null);
    }

    /// <summary>
    /// After a local sign-in (with the second factor, if any) of the account a pending link of MatIdentity was made for: the account gets the subject and
    /// follows the role claim, and the audit log says so. Null when the account or the subject is linked by now (nothing changes then).
    /// </summary>
    public async Task<User?> LinkExternalAsync(User user, ExternalIdentity identity, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(identity);
        var subject = identity.Subject?.Trim();
        if (string.IsNullOrEmpty(subject) || user.ExternalSubject is not null
            || await db.User.IgnoreQueryFilters().AnyAsync(u => u.ExternalSubject == subject, ct))
        {
            return null;
        }

        user.ExternalSubject = subject;
        await ApplyExternalRoleAsync(user, identity.Role, ct);
        await db.SaveChangesAsync(ct);
        cache.InvalidateUser(user.Id);
        await audit.WriteAsync("user.link.matidentity", "User", user.Id, $"{user.Email} mit MatIdentity verbunden", ct);
        return user;
    }

    /// <summary>The role of the claim <c>role</c> (<c>admin</c>, <c>user</c>), null for none or an unknown value (the local role stays then).</summary>
    public static PlatformRole? RoleOf(string? claim) => claim?.Trim().ToLowerInvariant() switch
    {
        "admin" => PlatformRole.Admin,
        "user" => PlatformRole.User,
        _ => null,
    };

    private const string DisabledMessage = "Dieses Konto ist deaktiviert.";

    /// <summary>The claim wins at every sign-in, except that it never takes the role from the last active administrator (nobody could administer then).</summary>
    private async Task ApplyExternalRoleAsync(User user, string? claim, CancellationToken ct)
    {
        if (RoleOf(claim) is not { } role || role == user.Role)
        {
            return;
        }

        if (user.Role == PlatformRole.Admin && !await db.User.AnyAsync(u => u.Id != user.Id && u.Role == PlatformRole.Admin && u.IsActive, ct))
        {
            return;
        }

        user.Role = role;
    }

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    public async Task SetActiveAsync(User user, bool active, CancellationToken ct = default)
    {
        user.IsActive = active;
        await db.SaveChangesAsync(ct);
        cache.InvalidateUser(user.Id);
        if (!active)
        {
            await signIn.EndAllSessionsAsync(user.Id, null, ct);
        }
    }
}
