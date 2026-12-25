using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Hosting;

/// <summary>The right a page or an endpoint needs (endpoint metadata, K-04; port of generation 2's <c>IRequirePermission</c>).</summary>
public interface IRequireRight
{
    /// <summary>The right (<c>module.right</c>).</summary>
    string Right { get; }

    /// <summary>Rights each of which is enough instead of <see cref="Right"/>.</summary>
    IReadOnlyList<string> Or => [];
}

/// <summary>Put on a page model: <c>[RequireRight("contacts.contact.read")]</c>. A base class passes it on to its pages.</summary>
/// <param name="right">The right the page needs.</param>
/// <param name="or">Rights each of which is enough instead.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class RequireRightAttribute(string right, params string[] or) : Attribute, IRequireRight
{
    public string Right { get; } = right;

    public IReadOnlyList<string> Or { get; } = or;
}

/// <summary><c>.RequireRight("…")</c> on an endpoint or a group of the API.</summary>
public static class RightEndpointExtensions
{
    /// <summary>The endpoint needs <paramref name="right"/>, or one of <paramref name="or"/>: without it the answer is 403 (401 without a sign-in).</summary>
    public static TBuilder RequireRight<TBuilder>(this TBuilder builder, string right, params string[] or)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(right);
        return builder.WithMetadata(new RequireRightAttribute(right, or));
    }
}

/// <summary>Where <see cref="RightGuard"/> sends nobody, and the page it shows without the right.</summary>
public sealed class RightGuardOptions
{
    /// <summary>The sign-in page of the host (the return address is added).</summary>
    public string LoginPath { get; set; } = "/Account/Login";

    /// <summary>The page of MatBiz.Web that says "no access" (<c>Pages/Forbidden.cshtml</c>).</summary>
    public string ForbiddenPage { get; set; } = "/Forbidden";
}

/// <summary>
/// The check of rights, after the lock of the modules (<see cref="ModuleGuard"/>): a page or an endpoint with <see cref="IRequireRight"/> asks
/// <see cref="BizActor.Has"/> for every right it names. Nobody goes to the sign-in (the API answers 401); without the right a page answers
/// 403 with a sentence and a way back (<see cref="RightGuardOptions.ForbiddenPage"/>), the API 403 as problem details with <c>code: "forbidden"</c>.
/// A key of another program counts as signed in.
/// </summary>
internal sealed class RightGuard(RequestDelegate next, RightGuardOptions options)
{
    private Endpoint? _forbidden;

    public async Task InvokeAsync(HttpContext context, IBizHost host)
    {
        var rights = context.GetEndpoint()?.Metadata.GetOrderedMetadata<IRequireRight>() ?? [];
        if (rights.Count == 0)
        {
            await next(context);
            return;
        }

        var actor = host.Actor;
        var api = context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);
        if (actor.PersonId is null && !actor.IsAdmin && actor.Channel != BizChannel.Key)
        {
            if (api)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }
            else
            {
                context.Response.Redirect(options.LoginPath + "?returnUrl=" + Uri.EscapeDataString(context.Request.Path + context.Request.QueryString));
            }

            return;
        }

        if (rights.All(r => May(actor, r)))
        {
            await next(context);
            return;
        }

        if (api)
        {
            await Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: BizActor.ForbiddenCode,
                detail: Text.T("kernel.Error.Forbidden"),
                extensions: new Dictionary<string, object?> { ["code"] = BizActor.ForbiddenCode, ["right"] = rights.First(r => !May(actor, r)).Right })
                .ExecuteAsync(context);
            return;
        }

        await ForbiddenPageAsync(context);
    }

    private static bool May(BizActor actor, IRequireRight needed) => actor.Has(needed.Right) || needed.Or.Any(actor.Has);

    // the page of "no access" in the layout of the app, in place of the one asked for (as UseStatusCodePagesWithReExecute would draw it)
    private async Task ForbiddenPageAsync(HttpContext context)
    {
        _forbidden ??= context.RequestServices.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .FirstOrDefault(e => string.Equals("/" + e.RoutePattern.RawText, options.ForbiddenPage, StringComparison.OrdinalIgnoreCase));
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        if (_forbidden?.RequestDelegate is not { } page)
        {
            return;
        }

        context.SetEndpoint(_forbidden);
        context.Request.RouteValues.Clear();
        context.Request.RouteValues["page"] = options.ForbiddenPage;
        await page(context);
    }
}
