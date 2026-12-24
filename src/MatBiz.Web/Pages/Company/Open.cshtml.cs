using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MatBiz.Web.Pages.Company;

/// <summary>
/// <c>GET /Company/Open/{companyId}?returnUrl=…</c> (D-04): opens a page of MatBiz in a given company. The desktop client works in a company of
/// its own choice; without this address its links would open in the company the browser used last. 404 for every company the person may not
/// work in (no member, unknown, inactive), and nothing changes then.
/// </summary>
public sealed class OpenModel(IBizHost host, CompanyResolver resolver, CompanyMemberService members) : CompanySwitchPageModel(host, resolver, members)
{
    /// <summary>
    /// Runs before the gate of the sign-in. A GET that changes something must not be started by a link on another website: the browser says so
    /// (<c>Sec-Fetch-Site: cross-site</c>), and such a call only gets the start page. A program or a typed address sends "none" or nothing.
    /// </summary>
    public override Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        Response.Headers.CacheControl = "no-store";
        if (string.Equals(Request.Headers["Sec-Fetch-Site"], "cross-site", StringComparison.OrdinalIgnoreCase))
        {
            context.Result = LocalRedirect("/");
            return Task.CompletedTask;
        }

        return next();
    }

    public async Task<IActionResult> OnGetAsync(Guid companyId, string? returnUrl, CancellationToken ct) =>
        await SwitchToAsync(companyId, ct) ? Back(returnUrl, "/") : NotFound();
}
