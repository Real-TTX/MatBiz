using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>
/// <c>POST /Company/Resume?company=…&amp;to=…</c> (D-04): a form that was refused because the browser works in another company than the one it was
/// drawn for goes on in its own: the company changes, then the browser sends the same fields to <c>to</c> (307 keeps method and body). The
/// company and the address come from the query alone, the body is the form's. 403 for a company the person may not work in; nothing changes then.
/// </summary>
[RequestFormLimits(ValueCountLimit = MaxFields)]
public sealed class ResumeModel(IBizHost host, CompanyResolver resolver, CompanyMemberService members) : CompanySwitchPageModel(host, resolver, members)
{
    /// <summary>More fields than any page takes (the list of dunning letters is the longest): each page keeps its own limit.</summary>
    public const int MaxFields = 20_000;

    public IActionResult OnGet() => LocalRedirect("/");

    public async Task<IActionResult> OnPostAsync([FromQuery(Name = "company")] Guid company, [FromQuery(Name = "to")] string? to, CancellationToken ct)
    {
        if (!await SwitchToAsync(company, ct))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return Url.IsLocalUrl(to) ? LocalRedirectPreserveMethod(to) : LocalRedirect("/");
    }
}
