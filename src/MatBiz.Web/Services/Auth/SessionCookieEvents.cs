using System.Security.Claims;
using MatBiz.Sdk.Security;
using MatBiz.Web.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace MatBiz.Web.Services.Auth;

/// <summary>Checks the session of every request against the database (through <see cref="SessionCache"/>) and keeps the claims current.</summary>
public sealed class SessionCookieEvents(SessionCache sessions) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var raw = context.Principal?.FindFirstValue(PlatformClaims.Session);
        if (!Guid.TryParse(raw, out var token))
        {
            await Reject(context);
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<PlatformDbContext>();
        var snapshot = await sessions.GetAsync(token, db, context.HttpContext.RequestAborted);
        if (snapshot is null)
        {
            await Reject(context);
            return;
        }

        // A role or a name changed since the cookie was issued: the claims follow the database.
        var principal = context.Principal!;
        if (principal.FindFirstValue(ClaimTypes.Role) != snapshot.Role.ToString() || principal.Identity?.Name != snapshot.DisplayName
            || principal.FindFirstValue(PlatformClaims.Tenant) != snapshot.TenantId?.ToString(System.Globalization.CultureInfo.InvariantCulture)
            || principal.FindFirstValue(PlatformClaims.TenantName) != snapshot.TenantName
            || principal.HasClaim(PlatformClaims.Totp, "1") != snapshot.HasTotp)
        {
            context.ReplacePrincipal(SignInService.BuildPrincipal(snapshot, token));
            context.ShouldRenew = true;
        }
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        context.Response.Redirect("/Account/AccessDenied");
        return Task.CompletedTask;
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    }

    private static async Task Reject(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(SignInService.CookieScheme);
    }
}
