using MatBiz.Kernel.Texts;
using MatBiz.Web.Api;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MatBiz.Web.Hosting;

/// <summary>
/// No text of a person contains the character NUL, and PostgreSQL stores none: a value with one failed deep in a query, as a 500. A request that
/// carries one in its query answers 400 here, before anything reads it; the client API as a problem with <c>code: "invalid_value"</c>. The values
/// of a form are looked at once they are read: <see cref="NulFormFilter"/> for the pages, <see cref="Filter"/> for the API.
/// </summary>
internal sealed class NulGuard(RequestDelegate next)
{
    /// <summary>The code of the API's answer.</summary>
    public const string Code = "invalid_value";

    public async Task InvokeAsync(HttpContext http)
    {
        // "%2500" is the text "%00", not the character: it does not contain "%00"
        if (http.Request.QueryString.Value is not { Length: > 0 } query || (!query.Contains("%00", StringComparison.Ordinal) && !query.Contains('\0')))
        {
            await next(http);
            return;
        }

        http.Response.Headers.CacheControl = "no-store";
        if (ClientApi.IsClientApi(http))
        {
            await ApiProblems.WriteAsync(http, Code, "api.Error.InvalidValue");
        }
        else
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
        }
    }

    /// <summary>The filter of the client API: the fields of a form (an upload with its note).</summary>
    public static async ValueTask<object?> Filter(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        // read once: the endpoint gets the same form
        var http = context.HttpContext;
        return http.Request.HasFormContentType && Has(await http.Request.ReadFormAsync(http.RequestAborted))
            ? ApiProblems.Result(Code, Text.T("api.Error.InvalidValue"))
            : await next(context);
    }

    /// <summary>Whether a name or a value of <paramref name="form"/> contains the character.</summary>
    public static bool Has(IFormCollection form)
    {
        ArgumentNullException.ThrowIfNull(form);
        return form.Any(f => f.Key.Contains('\0') || f.Value.Any(v => v?.Contains('\0') == true));
    }
}

/// <summary>The form of a page with the character NUL in a field answers 400, before a value is bound (after the check of the token, which reads the form).</summary>
internal sealed class NulFormFilter : IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.HttpContext.Features.Get<IFormFeature>()?.Form is { } form && NulGuard.Has(form))
        {
            context.Result = new BadRequestResult();
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
