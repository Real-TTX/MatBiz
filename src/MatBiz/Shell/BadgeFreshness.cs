using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Shell;

namespace MatBiz.Host.Shell;

/// <summary>
/// After every request that changes something (no GET, HEAD or OPTIONS) the counts of the menu are asked anew in its company, before the answer
/// leaves: the page the browser goes to next shows what the one who acts just did.
/// </summary>
public sealed class BadgeFreshness(RequestDelegate next, MenuBadgeCache badges)
{
    public Task InvokeAsync(HttpContext http, IBizHost host)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) && !HttpMethods.IsOptions(http.Request.Method))
        {
            http.Response.OnStarting(() =>
            {
                badges.Forget(host.Actor.CompanyId);
                return Task.CompletedTask;
            });
        }

        return next(http);
    }
}
