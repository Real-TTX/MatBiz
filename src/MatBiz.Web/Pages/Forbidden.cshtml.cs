using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages;

/// <summary>
/// "No access" (K-04): what <c>RightGuard</c> draws, with status 403, in place of a page whose right the actor lacks: one sentence and the way
/// back. The guard draws it for any method of the page asked for, so it answers every method the same and checks no form token.
/// </summary>
[IgnoreAntiforgeryToken]
public sealed class ForbiddenModel : PageModel
{
    public IActionResult OnGet() => Answer();

    public IActionResult OnPost() => Answer();

    private PageResult Answer()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Page();
    }
}
