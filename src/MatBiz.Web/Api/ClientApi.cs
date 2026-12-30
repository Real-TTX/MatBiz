using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using MatBiz.Contracts.Client;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;

namespace MatBiz.Web.Api;

/// <summary>The limits of the client API (K-16); a test may make them smaller.</summary>
public sealed class ClientApiLimits
{
    /// <summary><c>device/start</c> and <c>device/poll</c> together, per address and minute.</summary>
    public int SignInPerMinute { get; set; } = 30;

    /// <summary>Every other call, per key and minute.</summary>
    public int CallsPerMinute { get; set; } = 600;

    /// <summary>The greatest body of a call (an endpoint with <see cref="BodyLimit"/> takes more).</summary>
    public long MaxBodyBytes { get; set; } = 4 * 1024 * 1024;
}

/// <summary>
/// The one door for clients and other programs (K-16, ARCHITECTURE 5.5): <c>/api/apps/v1</c>. <see cref="ClientGroup"/> makes the group,
/// <see cref="MapClientApi"/> mounts the kernel's APIs (every class of <c>Api/Kernel</c> with <c>Map(RouteGroupBuilder)</c>), then the modules'
/// (<see cref="ModuleApis.MapModuleApis"/>); a path that is not there answers a JSON 404 from the edge (a wrong method keeps its 405); <see cref="UseClientApi"/> puts the edge into the pipeline
/// that keeps every answer of the group JSON. The browser's cookie never counts here: who calls says the key (the host's scheme).
/// </summary>
public static class ClientApi
{
    /// <summary>The rate limit of <c>device/start</c> and <c>device/poll</c>: per address.</summary>
    public const string SignInPolicy = "client-signin";

    /// <summary>The rate limit of every other call: per key.</summary>
    public const string CallPolicy = "client-calls";

    /// <summary>The group (<c>/api/apps/v1</c>): no anti-forgery, nothing cached, every rule of a service as a problem (<see cref="ApiProblems"/>).</summary>
    public static RouteGroupBuilder ClientGroup(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        return routes.MapGroup(MatBizWeb.ApiGroup).DisableAntiforgery().AddEndpointFilter(ApiProblems.Filter).NameEndpoints();
    }

    /// <summary>
    /// Mounts the client API into <paramref name="api"/> (<see cref="ClientGroup"/>): behind <paramref name="guard"/> (the host's check of the
    /// key: the standalone MatBiz its scheme <c>MatBizDevice</c>, later MatCloud its devices) and the rate limit of the key, with
    /// <c>Idempotency-Key</c> for every change, the kernel's APIs, then the modules'. A path that is not there needs no catch-all: the edge (<see cref="UseClientApi"/>) answers it as a JSON 404, and a wrong method keeps its 405.
    /// </summary>
    public static RouteGroupBuilder MapClientApi(this RouteGroupBuilder api, Func<RouteGroupBuilder, RouteGroupBuilder> guard)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(guard);

        var signedIn = guard(api.MapGroup(string.Empty))
            .RequireRateLimiting(CallPolicy)
            .AddEndpointFilter(IdempotencyFilter.InvokeAsync)
            .AddEndpointFilter(NulGuard.Filter);

        foreach (var map in KernelApis())
        {
            map(signedIn);
        }

        signedIn.MapModuleApis();
        return api;
    }

    /// <summary>The edge of the client API in the pipeline, after the routing and before the locks of the modules and the rights.</summary>
    public static IApplicationBuilder UseClientApi(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<ClientApiEdge>();
    }

    /// <summary>Whether <paramref name="http"/> is a call of the client API.</summary>
    public static bool IsClientApi(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.Request.Path.StartsWithSegments(MatBizWeb.ApiGroup, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The rate limits of the group and their answer (<c>429 rate_limited</c> as a problem).</summary>
    internal static void AddRateLimits(RateLimiterOptions options)
    {
        options.AddPolicy(SignInPolicy, http => http.Connection.RemoteIpAddress is { } address
            ? RateLimitPartition.GetFixedWindowLimiter(
                address.ToString(),
                _ => Window(http.RequestServices.GetRequiredService<ClientApiLimits>().SignInPerMinute))

            // a request without an address comes from inside the process (the tests' server), never from a device
            : RateLimitPartition.GetNoLimiter("local"));

        options.AddPolicy(CallPolicy, http => http.Request.Headers.Authorization.ToString() is { Length: > 0 } token
            ? RateLimitPartition.GetFixedWindowLimiter(
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))),
                _ => Window(http.RequestServices.GetRequiredService<ClientApiLimits>().CallsPerMinute))
            : RateLimitPartition.GetNoLimiter("nobody"));

        var before = options.OnRejected;
        options.OnRejected = async (context, ct) =>
        {
            if (IsClientApi(context.HttpContext))
            {
                await ApiProblems.WriteAsync(context.HttpContext, ApiCodes.RateLimited, "api.Error.RateLimited");
            }
            else if (before is not null)
            {
                await before(context, ct);
            }
        };
    }

    private static FixedWindowRateLimiterOptions Window(int perMinute) =>
        new() { PermitLimit = Math.Max(1, perMinute), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 };

    // every public static class of Api/Kernel with Map(RouteGroupBuilder), in the order of their names
    private static IEnumerable<Action<RouteGroupBuilder>> KernelApis() =>
        typeof(ClientApi).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: true, IsSealed: true } && t.Namespace == typeof(Kernel.MeApi).Namespace)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => t.GetMethod("Map", BindingFlags.Public | BindingFlags.Static, [typeof(RouteGroupBuilder)]))
            .OfType<MethodInfo>()
            .Select(m => (Action<RouteGroupBuilder>)(group => m.Invoke(null, [group.MapGroup(string.Empty).WithTags("kernel")])));
}

/// <summary>
/// The edge of the client API: nothing is cached (<c>Cache-Control: no-store</c>), a body above the limit answers <c>413 too_large</c>, a body
/// that is no JSON <c>400 invalid_json</c>, and every error without a body (a lock, a guard, a 405) becomes a problem: an answer of the group is
/// never an HTML page and never the sign-in.
/// </summary>
internal sealed class ClientApiEdge(RequestDelegate next, ClientApiLimits limits, ILogger<ClientApiEdge> logger)
{
    public async Task InvokeAsync(HttpContext http)
    {
        if (!ClientApi.IsClientApi(http))
        {
            await next(http);
            return;
        }

        http.Response.OnStarting(() =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });

        var limit = http.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize ?? limits.MaxBodyBytes;
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
        {
            feature.MaxRequestBodySize = limit;
        }

        if (http.Request.ContentLength > limit)
        {
            await ApiProblems.WriteAsync(http, ApiCodes.TooLarge, "api.Error.TooLarge", limit / (1024 * 1024));
            return;
        }

        // JSON is UTF-8; in another charset NulBody would not see the escape of a NUL, for it is decoded behind it
        if (http.Request.HasJsonContentType() && !TakesUtf8(http.Request))
        {
            await RequestProblemAsync(http, StatusCodes.Status415UnsupportedMediaType);
            return;
        }

        // JSON with the character NUL is refused while it is read, before the database gets a text it cannot store (NulGuard has the query and the forms)
        NulBody? body = null;
        if (http.Request.HasJsonContentType())
        {
            body = new NulBody(http.Request.Body);
            http.Request.Body = body;
        }

        // a change with Idempotency-Key: its body is read by the endpoint and hashed by the filter
        if (IdempotencyFilter.Applies(http.Request))
        {
            http.Request.EnableBuffering();
        }

        try
        {
            await next(http);
        }
        catch (BadHttpRequestException ex) when (!http.Response.HasStarted)
        {
            http.Response.Clear();
            if (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                await ApiProblems.WriteAsync(http, ApiCodes.TooLarge, "api.Error.TooLarge", limit / (1024 * 1024));
            }
            else if (body?.Found == true)
            {
                await ApiProblems.WriteAsync(http, NulGuard.Code, "api.Error.InvalidValue");
            }
            else
            {
                await ApiProblems.WriteAsync(http, ApiCodes.InvalidJson, "api.Error.InvalidJson");
            }

            return;
        }
        catch (Exception ex) when (!http.Response.HasStarted && !http.RequestAborted.IsCancellationRequested)
        {
            logger.LogError(ex, "The client API failed: {Method} {Path}", http.Request.Method, http.Request.Path);
            http.Response.Clear();
            http.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await Results.Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "error",
                detail: Text.In(http.RequestServices.GetRequiredService<IBizHost>().Actor.Language, "api.Error.Server"),
                extensions: new Dictionary<string, object?> { ["code"] = "error" }).ExecuteAsync(http);
            return;
        }

        if (http.Response.HasStarted || http.Response.StatusCode < 400)
        {
            return;
        }

        // an error without a body: the guard, the locks, the routing (405), a binding that failed
        var (code, key) = http.Response.StatusCode switch
        {
            StatusCodes.Status400BadRequest when body?.Found == true => (NulGuard.Code, "api.Error.InvalidValue"),
            StatusCodes.Status400BadRequest => (ApiCodes.InvalidJson, "api.Error.InvalidJson"),
            StatusCodes.Status401Unauthorized => (ApiCodes.Unauthorized, "api.Error.Unauthorized"),
            StatusCodes.Status403Forbidden => (ApiCodes.Forbidden, "kernel.Error.Forbidden"),
            StatusCodes.Status413PayloadTooLarge => (ApiCodes.TooLarge, "api.Error.TooLarge"),
            StatusCodes.Status429TooManyRequests => (ApiCodes.RateLimited, "api.Error.RateLimited"),
            _ => (ApiCodes.NotFound, "api.Error.NotFound"),
        };
        var status = http.Response.StatusCode;
        if (code == ApiCodes.NotFound && status is not StatusCodes.Status404NotFound)
        {
            // 405, 415 …: the status stays, the form is the group's
            await RequestProblemAsync(http, status);
            return;
        }

        await ApiProblems.WriteAsync(http, code, key, code == ApiCodes.TooLarge ? [limit / (1024 * 1024)] : []);
    }

    // a request that does not fit its path, by its status alone (405, 415)
    private static Task RequestProblemAsync(HttpContext http, int status)
    {
        http.Response.ContentType = "application/problem+json";
        return Results.Problem(
            statusCode: status,
            title: "http_" + status,
            detail: Text.In(http.RequestServices.GetRequiredService<IBizHost>().Actor.Language, "api.Error.Request"),
            extensions: new Dictionary<string, object?> { ["code"] = "http_" + status }).ExecuteAsync(http);
    }

    // no charset is UTF-8, and ASCII is a part of it; the name goes, for the framework fails at one in quotes (charset="utf-8")
    private static bool TakesUtf8(HttpRequest request)
    {
        if (request.GetTypedHeaders().ContentType is not { Charset.Length: > 0 } type)
        {
            return true;
        }

        var charset = HeaderUtilities.RemoveQuotes(type.Charset);
        type.Charset = default;
        request.ContentType = type.ToString();
        return charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase) || charset.Equals("us-ascii", StringComparison.OrdinalIgnoreCase);
    }
}
