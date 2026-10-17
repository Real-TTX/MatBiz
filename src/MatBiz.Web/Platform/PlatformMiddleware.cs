using System.Text.RegularExpressions;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Antiforgery;

namespace MatBiz.Web.Platform;

/// <summary>The pieces of the request pipeline that belong to the platform.</summary>
public static partial class PlatformMiddleware
{
    public const string CorrelationHeader = "X-Correlation-Id";

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex CorrelationPattern();

    /// <summary>
    /// The correlation id of a request: taken from <c>X-Correlation-Id</c> when the caller sends a sensible one, else made here. It is the trace identifier
    /// (the error page and the problem details show it), it is in every log line of the request and it is sent back.
    /// </summary>
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            var incoming = context.Request.Headers[CorrelationHeader].ToString();
            var id = CorrelationPattern().IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N")[..16];
            context.TraceIdentifier = id;
            context.Response.Headers[CorrelationHeader] = id;
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("MatBiz.Request");
            using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id }))
            {
                await next();
            }
        });

    /// <summary>
    /// After the sign-in: a page or endpoint of a module that is off in the tenant answers 404; a right the endpoint names (<see cref="IRequirePermission"/>)
    /// is checked (403 without it); an API call that changes something with the cookie of a browser has to carry the anti-forgery token
    /// (an API key does not: it cannot be sent by another site).
    /// </summary>
    public static IApplicationBuilder UsePlatformGuard(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            var endpoint = context.GetEndpoint();
            if (endpoint is null)
            {
                await next();
                return;
            }

            var platform = (PlatformContext)context.RequestServices.GetRequiredService<IPlatformContext>();
            var registry = context.RequestServices.GetRequiredService<ModuleRegistry>();
            var isApi = context.Request.Path.StartsWithSegments("/api");

            if (endpoint.Metadata.GetMetadata<ModuleEndpointMetadata>() is { } module && !registry.IsEnabled(module.ModuleId, platform.TenantId))
            {
                await Deny(context, StatusCodes.Status404NotFound, isApi, "Dieses Modul ist für den Mandanten nicht eingeschaltet.");
                return;
            }

            foreach (var requirement in endpoint.Metadata.GetOrderedMetadata<IRequirePermission>())
            {
                if (!platform.IsAuthenticated)
                {
                    await Deny(context, StatusCodes.Status401Unauthorized, isApi, "Bitte melde dich an.");
                    return;
                }

                if (!platform.Has(requirement.Permission))
                {
                    await Deny(context, StatusCodes.Status403Forbidden, isApi, $"Dafür fehlt das Recht {requirement.Permission}.");
                    return;
                }
            }

            if (isApi && context.Request.Path.StartsWithSegments("/api/v1") && platform.IsAuthenticated && !platform.IsApiKey
                && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method))
            {
                var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
                if (!await antiforgery.IsRequestValidAsync(context))
                {
                    await Deny(context, StatusCodes.Status400BadRequest, isApi, "Das Anti-Forgery-Token fehlt (Header RequestVerificationToken).");
                    return;
                }
            }

            await next();
        });

    private static async Task Deny(HttpContext context, int status, bool isApi, string message)
    {
        if (isApi)
        {
            await Results.Problem(statusCode: status, title: message, extensions: new Dictionary<string, object?> { ["correlationId"] = context.TraceIdentifier })
                .ExecuteAsync(context);
            return;
        }

        if (status == StatusCodes.Status401Unauthorized)
        {
            context.Response.Redirect("/Account/Login?ReturnUrl=" + Uri.EscapeDataString(context.Request.Path + context.Request.QueryString));
            return;
        }

        if (status == StatusCodes.Status403Forbidden)
        {
            context.Response.Redirect("/Account/AccessDenied");
            return;
        }

        context.Response.StatusCode = status;
    }

    /// <summary>The security headers of every answer. No inline scripts or styles anywhere (CSP <c>default-src 'self'</c>).</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

            // A remote plugin's page is shown in a sandboxed frame of its own origin: frame-src allows https (and http in a test setup) for that page only.
            var framesRemote = context.Request.Path.StartsWithSegments("/Plugins/View");
            headers["X-Frame-Options"] = "SAMEORIGIN";
            headers["Content-Security-Policy"] =
                "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; " +
                $"frame-src 'self'{(framesRemote ? " https: http:" : string.Empty)}; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";
            await next();
        });
}
