using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using MatBiz.Contracts.Client;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Web.Api;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Options;

namespace MatBiz.Host.Devices.Web;

/// <summary>
/// The scheme of the client API (<see cref="SchemeName"/>, K-16): <c>Authorization: Bearer mbz_…</c> is a device (<see cref="DeviceService.AuthenticateAsync"/>:
/// looked up by its hash, its account active, 20 seconds cached), <c>Bearer mbk_…</c> a key of another program (K-04,
/// <see cref="ApiKeyService.AuthenticateAsync"/>). What it finds goes into <see cref="RequestDevice"/>, from where the host makes the same actor as
/// for a session (<c>IBizHost.Actor</c>), with the device. A request of the client API never reads the browser's cookie
/// (<see cref="DeviceServices.SelectScheme"/>). A challenge answers 401 as a problem with <c>WWW-Authenticate: Bearer</c>.
/// </summary>
internal sealed class DeviceTokenHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The name of the scheme.</summary>
    public const string SchemeName = "MatBizDevice";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var token = header["Bearer ".Length..].Trim();
        var services = Context.RequestServices;
        var request = services.GetRequiredService<RequestDevice>();
        if (token.StartsWith(DeviceService.TokenPrefix, StringComparison.Ordinal))
        {
            var device = await services.GetRequiredService<DeviceService>()
                .AuthenticateAsync(token, Context.Connection.RemoteIpAddress?.ToString(), Context.RequestAborted);
            if (device is null)
            {
                return AuthenticateResult.Fail("The key of the device is not valid (any more).");
            }

            request.Device = device;
            return Success(device.PersonId.ToString(CultureInfo.InvariantCulture), device.Email, "device", device.Id.ToString("D"));
        }

        if (token.StartsWith(ApiKeyService.Prefix, StringComparison.Ordinal))
        {
            var key = await services.GetRequiredService<ApiKeyService>().AuthenticateAsync(token, Context.RequestAborted);
            if (key is null)
            {
                return AuthenticateResult.Fail("The key is not valid (any more).");
            }

            request.Key = key;
            return Success(key.KeyId.ToString("D"), key.Name, "key", key.KeyId.ToString("D"));
        }

        return AuthenticateResult.Fail("Not a key of MatBiz.");
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties) =>
        await ApiProblems.WriteAsync(Context, ApiCodes.Unauthorized, "api.Error.Unauthorized");

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        await ApiProblems.WriteAsync(Context, ApiCodes.Forbidden, "kernel.Error.Forbidden");

    private AuthenticateResult Success(string id, string name, string kind, string keyId)
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Name, name), new Claim("matbiz:" + kind, keyId)],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}

/// <summary>
/// The guard of the client API in the standalone MatBiz (<c>guard</c> of <c>MapClientApi</c>): a call goes through only with a device, a key of
/// another program (or, in the tests, an actor of the test door); otherwise <c>401 unauthorized</c>.
/// </summary>
internal static class ClientApiGuard
{
    /// <summary>Puts the guard on <paramref name="group"/>.</summary>
    public static RouteGroupBuilder Require(RouteGroupBuilder group) => group.AddEndpointFilter(async (context, next) =>
    {
        var actor = context.HttpContext.RequestServices.GetRequiredService<IBizHost>().Actor;
        if (actor.PersonId is null && !actor.IsAdmin && actor.Channel != BizChannel.Key)
        {
            context.HttpContext.Response.Headers.WWWAuthenticate = "Bearer";
            return ApiProblems.Result(ApiCodes.Unauthorized, Kernel.Texts.Text.T("api.Error.Unauthorized"));
        }

        return await next(context);
    });
}

/// <summary>
/// In front of the routing: a call of the client API whose <c>X-MatBiz-Company</c> names a company its key may not work in answers
/// <c>403 company_forbidden</c> before anything else looks at it.
/// </summary>
internal sealed class ClientApiGate(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http, RequestDevice request)
    {
        if (request.CompanyRefused && ClientApi.IsClientApi(http))
        {
            await ApiProblems.WriteAsync(http, ApiCodes.CompanyForbidden, "api.Error.CompanyForbidden");
            return;
        }

        await next(http);
    }
}

/// <summary>A device reads the API in the language of its account (before the wish of <c>Accept-Language</c>).</summary>
internal sealed class DeviceCultureProvider : RequestCultureProvider
{
    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext) =>
        Task.FromResult(httpContext.RequestServices.GetService<RequestDevice>()?.Device is { } device
            ? new ProviderCultureResult(device.Language, device.Language)
            : null);
}
