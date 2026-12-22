using System.Security.Claims;
using System.Text.Json;
using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MatBiz.Host.Accounts.Web;

/// <summary>
/// The cookie of a browser session (K-03): scheme <see cref="Scheme"/>, cookie <see cref="CookieName"/> (<c>HttpOnly</c>, <c>SameSite=Lax</c>,
/// <c>Secure</c> under HTTPS) with nothing but the token of the session row. Every request checks the row (<see cref="SessionCookieEvents"/>) and
/// finds the result with <see cref="Current"/>.
/// </summary>
public static class SessionCookie
{
    /// <summary>The authentication scheme.</summary>
    public const string Scheme = "matbiz";

    /// <summary>The name of the cookie.</summary>
    public const string CookieName = ".MatBiz.Session";

    /// <summary>The one claim of the cookie: the token of the session.</summary>
    public const string TokenClaim = "matbiz:session";

    /// <summary>How long a browser keeps the cookie at most; the session row decides much earlier (the days of the rules).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(90);

    private const string ItemKey = "MatBiz.Host.Session";

    /// <summary>Signs the browser in with the session <paramref name="token"/>.</summary>
    public static Task SignInAsync(HttpContext http, Guid token)
    {
        ArgumentNullException.ThrowIfNull(http);
        var identity = new ClaimsIdentity([new Claim(TokenClaim, token.ToString("D"))], Scheme);
        return http.SignInAsync(Scheme, new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true, AllowRefresh = false });
    }

    /// <summary>Takes the cookie away (the session row is ended by <see cref="SignInService.EndSessionAsync"/>).</summary>
    public static Task SignOutAsync(HttpContext http) => http.SignOutAsync(Scheme);

    /// <summary>The token of the request's cookie; null without one.</summary>
    public static Guid? Token(HttpContext http) =>
        Guid.TryParse(http?.User.FindFirst(TokenClaim)?.Value, out var token) ? token : null;

    /// <summary>The valid session of the request; null for nobody.</summary>
    internal static SessionSnapshot? Current(HttpContext? http) => http?.Items[ItemKey] as SessionSnapshot;

    internal static void Keep(HttpContext http, SessionSnapshot snapshot) => http.Items[ItemKey] = snapshot;

    internal static void Forget(HttpContext http) => http.Items.Remove(ItemKey);

    /// <summary>The cookie's options.</summary>
    internal static void Configure(CookieAuthenticationOptions o)
    {
        o.Cookie.Name = CookieName;
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.Cookie.IsEssential = true;
        o.ExpireTimeSpan = MaxAge;
        o.SlidingExpiration = false;
        o.EventsType = typeof(SessionCookieEvents);

        // The cookie's own expiry follows the wall clock of the browser; whether the session is still valid says its row (the app's clock).
        o.TimeProvider = TimeProvider.System;
    }
}

/// <summary>Checks the session of every request against its row (<see cref="SignInService.ValidateAsync"/>, 15 seconds cached) and keeps the answer for the request.</summary>
internal sealed class SessionCookieEvents : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var http = context.HttpContext;
        var snapshot = Guid.TryParse(context.Principal?.FindFirst(SessionCookie.TokenClaim)?.Value, out var token)
            ? await http.RequestServices.GetRequiredService<SignInService>().ValidateAsync(token, http.RequestAborted)
            : null;
        if (snapshot is null)
        {
            context.RejectPrincipal();
            await http.SignOutAsync(SessionCookie.Scheme);
            return;
        }

        SessionCookie.Keep(http, snapshot);
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}

/// <summary>
/// The note between "the password was right" and "the code was right" (port of generation 2): a protected cookie that holds the person for five
/// minutes. It is no session; it only tells <c>/Account/TwoFactor</c> who passed the first step.
/// </summary>
internal sealed class TwoFactorTicket(IDataProtectionProvider provider, TimeProvider clock)
{
    public const string CookieName = ".MatBiz.TwoFactor";

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly IDataProtector _protector = provider.CreateProtector("MatBiz.Accounts.TwoFactorTicket.v1");

    public void Issue(HttpContext http, long personId, string? returnUrl)
    {
        var expires = clock.GetUtcNow() + Lifetime;
        var json = JsonSerializer.Serialize(new Payload(personId, expires.ToUnixTimeSeconds(), returnUrl));
        http.Response.Cookies.Append(CookieName, _protector.Protect(json), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = http.Request.IsHttps,
            Path = "/Account",
            MaxAge = Lifetime,
            IsEssential = true,
        });
    }

    public (long PersonId, string? ReturnUrl)? Read(HttpContext http)
    {
        if (!http.Request.Cookies.TryGetValue(CookieName, out var value) || string.IsNullOrEmpty(value))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(value));
            return payload is null || payload.ExpiresUnix < clock.GetUtcNow().ToUnixTimeSeconds() ? null : (payload.PersonId, payload.ReturnUrl);
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return null;
        }
    }

    public void Clear(HttpContext http) => http.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/Account" });

    private sealed record Payload(long PersonId, long ExpiresUnix, string? ReturnUrl);
}

/// <summary>
/// The gate of every page (K-03): nobody is sent to the sign-in (a page with <c>[AllowAnonymous]</c> stays open), and a person whom the rules
/// want to have a second step is sent to <c>/Account/Security</c> until it is set up. Who acts says <see cref="IBizHost"/>, so the test door
/// passes as well.
/// </summary>
internal sealed class SignInGate : IAsyncPageFilter
{
    /// <summary>The sign-in page.</summary>
    public const string LoginPath = "/Account/Login";

    /// <summary>The page of the second step.</summary>
    public const string SecurityPath = "/Account/Security";

    private static readonly string[] OpenWhileSettingUp = [SecurityPath, "/Account/Logout", "/Account/Theme"];

    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var open = http.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is not null;
        if (!open)
        {
            var actor = http.RequestServices.GetRequiredService<IBizHost>().Actor;
            if (actor.PersonId is null && !actor.IsAdmin)
            {
                context.Result = new RedirectResult(LoginPath + "?returnUrl=" + Uri.EscapeDataString(http.Request.Path + http.Request.QueryString));
                return;
            }

            if (SessionCookie.Current(http) is { MustSetUpSecondStep: true }
                && !OpenWhileSettingUp.Any(p => http.Request.Path.Equals(p, StringComparison.OrdinalIgnoreCase)))
            {
                context.Result = new RedirectResult(SecurityPath);
                return;
            }
        }

        await next();
    }
}

/// <summary>The pages of the administration of accounts (<c>/Settings/Users</c>, <c>/Settings/Security</c>): everybody but an administrator gets 403.</summary>
internal sealed class AdministratorsOnly : IAsyncPageFilter
{
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        if (!context.HttpContext.RequestServices.GetRequiredService<IBizHost>().Actor.IsAdmin)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
            return;
        }

        await next();
    }
}

/// <summary>A signed-in person reads the pages in the language of its account (before the browser's wish).</summary>
internal sealed class SessionCultureProvider : RequestCultureProvider
{
    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext) =>
        Task.FromResult(SessionCookie.Current(httpContext) is { } session ? new ProviderCultureResult(session.Language, session.Language) : null);
}
