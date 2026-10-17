using System.Globalization;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Services.Auth;
using MatPlatform;

namespace MatBiz.Web.Platform;

/// <summary>
/// MatBiz's side of the sign-in through MatIdentity (MatPlatform <see cref="IMatIdentityUsers"/>): the person becomes a local user by
/// <see cref="UserService.SignInExternalAsync"/> (by <c>sub</c>, else a new user; the claim <c>role</c> when it is there) and gets a session like a local
/// sign-in, keeping the ID token for the sign-out at MatIdentity. An account with the same e-mail address is not linked by the address: the answer is
/// <see cref="MatIdentitySignInResult.LinkRequired"/>, and the sign-in page links it after its password (<see cref="MatIdentityPendingLink"/>).
/// MatIdentity has checked the person (and its second factor) already, so the session starts without the local second step.
/// </summary>
public sealed class MatBizIdentityUsers(UserService users, SignInService signIn, IAuditLog audit) : IMatIdentityUsers
{
    public async Task<MatIdentitySignInResult> SignInAsync(MatIdentityPerson person, HttpContext http, CancellationToken ct)
    {
        var result = await users.SignInExternalAsync(new ExternalIdentity(person.Subject, person.Email, person.Name, person.PreferredUserName, person.Role), ct);
        if (result.LinkUserId is { } linkUserId)
        {
            return MatIdentitySignInResult.LinkRequired(linkUserId.ToString(CultureInfo.InvariantCulture));
        }

        if (result.User is not { } user)
        {
            return MatIdentitySignInResult.Refused(result.Error ?? "refused");
        }

        await signIn.StartSessionAsync(http, user, ct, person.IdToken);
        await audit.WriteAsync("signin.matidentity", "User", user.Id, user.Email, ct);
        return MatIdentitySignInResult.Success();
    }
}
