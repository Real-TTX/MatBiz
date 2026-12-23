using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace MatBiz.Web.Api;

/// <summary>
/// <c>Idempotency-Key</c> for every <c>POST</c>, <c>PUT</c>, <c>PATCH</c> and <c>DELETE</c> of the client API (K-16, table <c>kernel.IdempotencyKey</c>):
/// the first call with a key runs and its answer is kept for 24 hours; the same key with the same body gets that answer again and changes
/// nothing; with another body <c>422 idempotency_mismatch</c>; while the first call still runs <c>409 idempotency_in_progress</c>. A key
/// belongs to the key of the request (device or program) and the company. A call with a key runs to its end even when the client gives up
/// meanwhile: stopped in the middle it could be done and yet leave no answer, and the client that asks again would do it twice. Without the header
/// the call runs as it is.
/// </summary>
public static class IdempotencyFilter
{
    private static readonly HashSet<string> Changing = new(StringComparer.OrdinalIgnoreCase) { "POST", "PUT", "PATCH", "DELETE" };

    /// <summary>Whether a request may carry a key: then the edge keeps its body readable twice.</summary>
    internal static bool Applies(HttpRequest request) =>
        Changing.Contains(request.Method) && request.Headers.ContainsKey(ApiHeaders.IdempotencyKey);

    /// <summary>The endpoint filter.</summary>
    public static async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        if (!Applies(http.Request))
        {
            return await next(context);
        }

        var key = http.Request.Headers[ApiHeaders.IdempotencyKey].ToString().Trim();
        if (key.Length is 0 or > IdempotencyStore.MaxKeyLength)
        {
            return ApiProblems.Result(ApiCodes.Invalid, Text.T("api.Error.IdempotencyKey", IdempotencyStore.MaxKeyLength), ApiHeaders.IdempotencyKey);
        }

        var store = http.RequestServices.GetRequiredService<IdempotencyStore>();
        var actor = http.RequestServices.GetRequiredService<IBizHost>().Actor;
        var begin = await store.BeginAsync(
            ActorKey(http, actor),
            key,
            http.Request.Method.ToUpperInvariant(),
            http.Request.Path.Value ?? string.Empty,
            await BodyHashAsync(http.Request),
            CancellationToken.None);

        switch (begin.Outcome)
        {
            case IdempotencyOutcome.Mismatch:
                return ApiProblems.Result(ApiCodes.IdempotencyMismatch, Text.T("api.Error.IdempotencyMismatch"), ApiHeaders.IdempotencyKey);
            case IdempotencyOutcome.InProgress:
                return ApiProblems.Result(ApiCodes.IdempotencyInProgress, Text.T("api.Error.IdempotencyInProgress"), ApiHeaders.IdempotencyKey);
            case IdempotencyOutcome.Replay:
                http.Response.Headers["Idempotent-Replayed"] = "true";
                return begin.Response is null
                    ? Results.StatusCode(begin.Status)
                    : Results.Text(begin.Response, begin.Status >= 400 ? "application/problem+json" : "application/json", Encoding.UTF8, begin.Status);
        }

        var id = begin.Id!.Value;
        object? result;
        var gone = http.RequestAborted;
        try
        {
            // the token the endpoint got as an argument, and the one it may read itself
            for (var i = 0; i < context.Arguments.Count; i++)
            {
                if (context.Arguments[i] is CancellationToken)
                {
                    context.Arguments[i] = CancellationToken.None;
                }
            }

            http.RequestAborted = CancellationToken.None;
            result = await next(context);
        }
        catch (BizException ex)
        {
            result = ApiProblems.FromException(ex);
        }
        catch
        {
            await store.AbandonAsync(id, CancellationToken.None);
            throw;
        }
        finally
        {
            http.RequestAborted = gone;
        }

        var (status, body) = Capture(result, http);
        if (status >= 500)
        {
            await store.AbandonAsync(id, CancellationToken.None);
        }
        else
        {
            await store.CompleteAsync(id, status, body, CancellationToken.None);
        }

        return result;
    }

    // the token of the request (device or program) or, at the test door, the actor; and the company
    private static string ActorKey(HttpContext http, BizActor actor)
    {
        var who = http.Request.Headers.Authorization.ToString() is { Length: > 0 } token
            ? token
            : $"actor:{actor.PersonId}:{actor.Channel}:{actor.DisplayName}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(who)))[..40] + ":" + actor.CompanyId;
    }

    private static async Task<string> BodyHashAsync(HttpRequest request)
    {
        if (!request.Body.CanSeek)
        {
            return string.Empty;
        }

        request.Body.Position = 0;
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(request.Body, request.HttpContext.RequestAborted));
        request.Body.Position = 0;
        return hash;
    }

    private static (int Status, string? Body) Capture(object? result, HttpContext http)
    {
        var status = result switch
        {
            IStatusCodeHttpResult { StatusCode: { } code } => code,
            IResult => StatusCodes.Status200OK,
            _ => StatusCodes.Status200OK,
        };
        var value = result switch
        {
            ProblemHttpResult problem => problem.ProblemDetails,
            IValueHttpResult valued => valued.Value,
            IResult => null,
            _ => result,
        };
        if (value is null)
        {
            return (status, null);
        }

        // what is shown once (a new secret) never lands in the store
        if (value is IReplayRedacted redacted)
        {
            value = redacted.ForReplay();
        }

        var options = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        return (status, JsonSerializer.Serialize(value, value.GetType(), options));
    }
}
