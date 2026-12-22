using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>
/// The switch to another company (<c>POST /Company/Switch</c>, the shell draws the choice with K-11): checks that the person may work there,
/// keeps the wish in the cookie <see cref="CompanyResolver.CookieName"/> (only the company's id; the host checks it again on every request),
/// notes it as the last one used and goes back to <see cref="ReturnUrl"/> when that is an address of MatBiz.
/// </summary>
public sealed class SwitchModel(IBizHost host, CompanyResolver resolver, CompanyMemberService members) : UiPageModel
{
    /// <summary>How long the browser keeps the choice.</summary>
    public static readonly TimeSpan CookieAge = TimeSpan.FromDays(365);

    /// <summary>The company to work in.</summary>
    [BindProperty]
    public Guid Id { get; set; }

    /// <summary>Where to go afterwards: a local address, else the start page.</summary>
    [BindProperty]
    public string? ReturnUrl { get; set; }

    public IActionResult OnGet() => LocalRedirect("/");

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var actor = host.Actor;
        if (actor.PersonId is null && !actor.IsAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // the same rule as on every request: active, and a member (or an administrator)
        var company = await resolver.ResolveAsync(actor.PersonId, actor.IsAdmin, Id, ct);
        if (company is null || company.AppId != Id)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        Remember(Response, company.AppId, Request.IsHttps);

        if (actor.PersonId is { } personId)
        {
            await members.TouchAsync(personId, company.Id, ct);
        }

        return Back(ReturnUrl, "/");
    }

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
}
