using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Client;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Http.Metadata;

namespace MatBiz.Web.Api;

/// <summary>
/// The one form of every error of the client API (K-16, docs/API.md): <c>application/problem+json</c> with <c>type</c>, <c>title</c>, <c>status</c>,
/// <c>detail</c> (in the person's language), <c>code</c> (fixed and English), <c>field</c> and, for a conflict, <c>current</c>. The two
/// <c>device</c> calls carry <c>error</c> and <c>message</c> as well (MatKit, <c>MatDeviceClient</c>). <see cref="Filter"/> turns what a service
/// throws (<see cref="BizException"/>, <see cref="BizConflictException"/>) into it; <see cref="StatusOf"/> says the status of a code.
/// </summary>
public static class ApiProblems
{
    /// <summary>The address the <c>type</c> of a problem starts with; the code follows.</summary>
    public const string TypeBase = "https://github.com/Real-TTX/MatBiz/blob/next/docs/API.md#";

    private static readonly HashSet<string> Conflicts = new(StringComparer.Ordinal)
    {
        ApiCodes.Conflict, ApiCodes.IdempotencyInProgress, "type_fixed", "key_taken", "name_taken", "id_taken", "role_standard", "role_has_members", "module_requires", "module_required_by",
        "read_running", "already_matched", "busy", "code_taken", "shift_open", "shift_closed", "shift_moved", "no_open_shift", "total_changed", "key_reused",

        AssistantErrors.NotConnected, AssistantErrors.Off, AssistantErrors.Decided,
        ArchiveErrors.NotConnected, ArchiveErrors.NoTaker, "archive_off", "archive_no_tag",
    };

    /// <summary>The status of a code: 400, 401, 403, 404, 409, 413, 429, else 422.</summary>
    public static int StatusOf(string code) => code switch
    {
        ApiCodes.InvalidJson or NulGuard.Code => StatusCodes.Status400BadRequest,
        ApiCodes.Unauthorized => StatusCodes.Status401Unauthorized,
        ApiCodes.Forbidden or ApiCodes.CompanyForbidden => StatusCodes.Status403Forbidden,
        ApiCodes.NotFound or ApiCodes.ModuleOff or "no_company" or "module_unknown" => StatusCodes.Status404NotFound,
        ApiCodes.TooLarge => StatusCodes.Status413PayloadTooLarge,
        ApiCodes.RateLimited or AssistantErrors.Limit => StatusCodes.Status429TooManyRequests,
        _ when Conflicts.Contains(code) => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status422UnprocessableEntity,
    };

    /// <summary>A problem with <paramref name="code"/> (its status from <see cref="StatusOf"/> unless given).</summary>
    public static IResult Result(string code, string detail, string? field = null, object? current = null, int? status = null, IDictionary<string, object?>? more = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        return Results.Problem(
            statusCode: status ?? StatusOf(code),
            title: code,
            detail: detail,
            type: TypeBase + code.Replace('_', '-'),
            extensions: Extensions(code, field, current, more));
    }

    /// <summary>The <c>401</c> of an endpoint of the client API; it says <c>WWW-Authenticate: Bearer</c> like every other one.</summary>
    public static IResult Unauthorized(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        http.Response.Headers.WWWAuthenticate = "Bearer";
        return Result(ApiCodes.Unauthorized, Text.T("api.Error.Unauthorized"));
    }

    /// <summary>What a rule of a service said: its code, its text, its field; a conflict with the revision stored now.</summary>
    public static IResult FromException(BizException exception, object? current = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var detail = Text.T(exception.TextKey, [.. exception.Args]);
        if (exception is BizConflictException conflict)
        {
            return Result(ApiCodes.Conflict, detail, exception.Field, current, StatusCodes.Status409Conflict, new Dictionary<string, object?> { ["currentRevision"] = conflict.CurrentRevision });
        }

        return Result(exception.Code, detail, exception.Field);
    }

    /// <summary>The filter of the group: a <see cref="BizException"/> of an endpoint becomes its problem.</summary>
    public static async ValueTask<object?> Filter(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        try
        {
            return await next(context);
        }
        catch (BizException ex)
        {
            return FromException(ex);
        }
    }

    /// <summary>
    /// Writes a problem straight into the response (middleware, the scheme of the key, the rate limit), in the language of the actor;
    /// <c>401</c> also says <c>WWW-Authenticate: Bearer</c>.
    /// </summary>
    public static async Task WriteAsync(HttpContext http, string code, string textKey, params object[] args)
    {
        ArgumentNullException.ThrowIfNull(http);
        var language = http.RequestServices.GetService<IBizHost>()?.Actor.Language ?? BizLanguages.Default;
        var detail = Text.In(language, textKey, args);
        var status = StatusOf(code);
        if (status == StatusCodes.Status401Unauthorized)
        {
            http.Response.Headers.WWWAuthenticate = "Bearer";
        }

        http.Response.StatusCode = status;
        var more = IsDeviceCall(http) ? new Dictionary<string, object?> { ["error"] = code, ["message"] = detail } : null;
        await Results.Problem(statusCode: status, title: code, detail: detail, type: TypeBase + code.Replace('_', '-'), extensions: Extensions(code, null, null, more))
            .ExecuteAsync(http);
    }

    /// <summary>The problem of a <c>device</c> call: with <c>error</c> and <c>message</c>.</summary>
    public static IResult Device(string code, string detail, int? status = null) =>
        Result(code, detail, status: status, more: new Dictionary<string, object?> { ["error"] = code, ["message"] = detail });

    /// <summary>Whether the request is <c>device/start</c> or <c>device/poll</c>.</summary>
    internal static bool IsDeviceCall(HttpContext http) =>
        http.Request.Path.StartsWithSegments(MatBizWeb.ApiGroup + "/device/start", StringComparison.OrdinalIgnoreCase)
        || http.Request.Path.StartsWithSegments(MatBizWeb.ApiGroup + "/device/poll", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, object?> Extensions(string code, string? field, object? current, IDictionary<string, object?>? more)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        if (field is not null)
        {
            extensions["field"] = field;
        }

        if (current is not null)
        {
            extensions["current"] = current;
        }

        foreach (var (key, value) in more ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        return extensions;
    }
}

/// <summary>The greatest body an endpoint of the client API takes, when it is more than the 4 MB of the group (a file).</summary>
/// <param name="MaxRequestBodySize">The bytes.</param>
public sealed record BodyLimit(long? MaxRequestBodySize) : IRequestSizeLimitMetadata;
