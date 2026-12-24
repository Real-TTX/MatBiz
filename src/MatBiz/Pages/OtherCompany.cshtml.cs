using MatBiz.Host.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Host.Pages;

/// <summary>
/// "This form belongs to another company" (D-04): what <see cref="FormCompanyGuard"/> draws, with status 409, in place of the page a form was sent
/// to. It holds what was typed as hidden fields; its button sends them to <c>/Company/Resume</c>, which switches the company and passes the form on.
/// A file does not come back (a browser never fills one in): the page the form belongs to asks for it again and shows the rest as typed.
/// The guard has read the token already, so this page checks none; opened on its own it leads to the start page.
/// </summary>
[IgnoreAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OtherCompanyModel(Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions> antiforgery) : PageModel
{
    /// <summary>Why the form was refused.</summary>
    public FormCompanyRefusal Refusal { get; private set; } = null!;

    /// <summary>What was typed: every field of the form but its token, in its order.</summary>
    public IReadOnlyList<(string Name, string Value)> Fields { get; private set; } = [];

    public IActionResult OnGet() => LocalRedirect("/");

    public IActionResult OnPost()
    {
        if (HttpContext.Features.Get<FormCompanyRefusal>() is not { } refusal)
        {
            return LocalRedirect("/");
        }

        Refusal = refusal;
        Fields = [.. Request.Form
            .Where(f => f.Key != antiforgery.Value.FormFieldName)
            .SelectMany(f => f.Value.Select(v => (f.Key, v ?? string.Empty)))];
        Response.StatusCode = StatusCodes.Status409Conflict;
        return Page();
    }
}
