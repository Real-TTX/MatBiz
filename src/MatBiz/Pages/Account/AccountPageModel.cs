using MatBiz.Contracts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Account;

/// <summary>What the pages of the accounts share: where a request comes from, a safe way back, an error of the business layer at its field.</summary>
internal abstract class AccountPageModel : UiPageModel
{
    /// <summary>Where the request comes from, for a new session.</summary>
    protected SessionOrigin Origin() => new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString());

    /// <summary><paramref name="returnUrl"/> when it is an address of this app (<c>/…</c>, not <c>//…</c>), else <paramref name="fallback"/>.</summary>
    protected string SafeReturn(string? returnUrl, string fallback = "/") =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : fallback;

    /// <summary>The session of this browser; null for nobody (or the test door).</summary>
    protected SessionSnapshot? Session => SessionCookie.Current(HttpContext);

    /// <summary>Shows what a rule of the business layer said, at its field (<paramref name="prefix"/> before the field's name).</summary>
    protected void ShowError(BizException ex, string? prefix = null) =>
        AddError(ex.Field is null ? null : prefix + ex.Field, Text.T(ex.TextKey, [.. ex.Args]));

    /// <summary>
    /// Opens a session for <paramref name="personId"/>, sets the cookie and answers where the person goes: <paramref name="returnUrl"/> when it is
    /// local, else the start; an administrator of an installation without any company goes to the page of a new company.
    /// </summary>
    protected async Task<IActionResult> SignInAsync(SignInService signIn, long personId, string? returnUrl)
    {
        var token = await signIn.StartSessionAsync(personId, Origin(), Ct);
        await SessionCookie.SignInAsync(HttpContext, token);

        var services = HttpContext.RequestServices;
        var person = (await services.GetRequiredService<IAccounts>().FindAsync([personId], Ct)).FirstOrDefault();
        if (person is { IsAdmin: true })
        {
            using (services.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
            {
                if ((await services.GetRequiredService<CompanyMemberService>().ChoicesAsync(personId, isAdmin: true, Ct)).Count == 0)
                {
                    return LocalRedirect(NewCompanyPath);
                }
            }
        }

        return LocalRedirect(SafeReturn(returnUrl));
    }

    /// <summary>The page of a new company (K-02).</summary>
    public const string NewCompanyPath = "/Settings/Companies/Edit";
}
