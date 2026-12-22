using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatPlatform;
using Microsoft.AspNetCore.Authentication;

namespace MatBiz.Host.Platform;

/// <summary>
/// MatBiz's side of the sign-in through MatIdentity (C-02, MatPlatform <see cref="IMatIdentityUsers"/>): the person becomes an account through
/// <see cref="IExternalSignIn"/> (by <c>sub</c>, else by its address, else a new account) and gets a session like a local sign-in, with the ID token and
/// the <c>sid</c> of MatIdentity and without the local second step. An account with the same address answers
/// <see cref="MatIdentitySignInResult.LinkRequired"/>: with an address MatIdentity confirmed it is linked right away (<see cref="IMatIdentityAccountLinks"/>),
/// otherwise MatPlatform does not link it. The back-channel logout ends the sessions (<see cref="IMatIdentitySessions"/>).
/// It calls only <see cref="IExternalSignIn"/> and the session cookie: the rules of the accounts are there.
/// </summary>
public sealed class MatBizIdentityUsers(IExternalSignIn external, ILogger<MatBizIdentityUsers> logger)
    : IMatIdentityUsers, IMatIdentityAccountLinks, IMatIdentitySessions
{
    /// <summary>The page a refused person lands on (<see cref="MatIdentitySignInOptions.AccessDeniedPath"/>).</summary>
    public const string AccessDeniedPath = "/Account/AccessDenied";

    public async Task<MatIdentitySignInResult> SignInAsync(MatIdentityPerson person, HttpContext http, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(http);
        var result = await external.ResolveAsync(PersonOf(person), ct);
        return result.Outcome switch
        {
            ExternalSignInOutcome.LinkRequired => MatIdentitySignInResult.LinkRequired(result.LinkAccountId!.Value.ToString("D")),
            ExternalSignInOutcome.Refused => MatIdentitySignInResult.Refused(result.Reason ?? "refused"),
            _ => await StartAsync(result.Person!, person, http, ct),
        };
    }

    public async Task<MatIdentitySignInResult> LinkVerifiedAsync(string account, MatIdentityPerson person, HttpContext http, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(http);
        if (!Guid.TryParse(account, out var accountId))
        {
            return MatIdentitySignInResult.Refused("unknown_account");
        }

        var result = await external.LinkAsync(accountId, PersonOf(person), ct);
        return result.Succeeded
            ? await StartAsync(result.Person!, person, http, ct)
            : MatIdentitySignInResult.Refused(result.Reason ?? "refused");
    }

    public async Task EndSessionsAsync(string? subject, string? sessionId, CancellationToken ct)
    {
        var ended = await external.EndSessionsAsync(subject, sessionId, ct);
        logger.LogInformation("MatIdentity signed out {Subject} (sid {SessionId}): {Count} session(s) ended", subject, sessionId, ended);
    }

    /// <summary>The person of MatPlatform as the accounts know it.</summary>
    public static ExternalPerson PersonOf(MatIdentityPerson person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return new ExternalPerson(person.Subject, person.Email, person.EmailVerified, person.Name, person.PreferredUserName, person.Role);
    }

    private async Task<MatIdentitySignInResult> StartAsync(PersonDto account, MatIdentityPerson person, HttpContext http, CancellationToken ct)
    {
        var token = await external.StartSessionAsync(account.Id, new ExternalSession(
            person.IdToken, person.SessionId, http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString()), ct);
        await SessionCookie.SignInAsync(http, token);
        return MatIdentitySignInResult.Success();
    }
}

/// <summary>Registering the sign-in through MatIdentity (C-02).</summary>
internal static class IdentityServices
{
    /// <summary>
    /// The sign-in through MatIdentity on the session cookie of K-03 when <paramref name="platform"/> names an authority (<c>MATIDENTITY_AUTHORITY</c>,
    /// <c>MATIDENTITY_CLIENT_ID</c>, <c>MATIDENTITY_CLIENT_SECRET</c>, <c>MATIDENTITY_INTERNAL_URL</c>); without it nothing changes.
    /// </summary>
    public static IServiceCollection AddMatBizIdentity(this IServiceCollection services, MatPlatformSettings platform)
    {
        services.AddAuthentication().AddMatIdentitySignIn<MatBizIdentityUsers>(platform, o =>
        {
            o.CookieScheme = SessionCookie.Scheme;
            o.LoginPath = SignInGate.LoginPath;
            o.AccessDeniedPath = MatBizIdentityUsers.AccessDeniedPath;
        });
        return services;
    }
}
