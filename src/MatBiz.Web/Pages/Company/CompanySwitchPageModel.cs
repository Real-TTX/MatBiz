using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatUi.Razor;

namespace MatBiz.Web.Pages.Company;

/// <summary>
/// The base of the ways into another company: <c>POST /Company/Switch</c> (the choice of the shell), <c>GET /Company/Open/{companyId}</c> (a link
/// of the desktop client) and <c>POST /Company/Resume</c> (a form that goes on in the company it was drawn for). They check that the person may work there, keep the wish in the cookie
/// <see cref="CompanyResolver.CookieName"/> (only the company's id; the host checks it again on every request) and note it as the last one used.
/// </summary>
public abstract class CompanySwitchPageModel(IBizHost host, CompanyResolver resolver, CompanyMemberService members) : UiPageModel
{
    /// <summary>How long the browser keeps the choice.</summary>
    public static readonly TimeSpan CookieAge = TimeSpan.FromDays(365);

    /// <summary>Keeps <paramref name="companyId"/> as the company of this browser (checked again on every request).</summary>
    public static void Remember(HttpResponse response, Guid companyId, bool isHttps)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Append(CompanyResolver.CookieName, companyId.ToString("D"), new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = isHttps,
            Path = "/",
            MaxAge = CookieAge,
        });
    }

    /// <summary>
    /// Goes to the company <paramref name="companyId"/>. False, and nothing has changed, when the one who acts may not work there: nobody, no
    /// member, an unknown or an inactive company. The answer never says which of them it was.
    /// </summary>
    protected async Task<bool> SwitchToAsync(Guid companyId, CancellationToken ct)
    {
        var actor = host.Actor;

        // the same rule as on every request: active, and a member (or an administrator); without the wish it answers another company
        var company = await resolver.ResolveAsync(actor.PersonId, actor.IsAdmin, companyId, ct);
        if (company is null || company.AppId != companyId)
        {
            return false;
        }

        // the browser works there already: there is nothing to note (the desktop client opens every page through such a link)
        var isOpen = actor.CompanyId == company.Id;
        if (isOpen && Guid.TryParse(Request.Cookies[CompanyResolver.CookieName], out var kept) && kept == company.AppId)
        {
            return true;
        }

        Remember(Response, company.AppId, Request.IsHttps);
        if (!isOpen && actor.PersonId is { } personId)
        {
            await members.TouchAsync(personId, company.Id, ct);
        }

        return true;
    }
}
