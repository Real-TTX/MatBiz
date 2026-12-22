using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages.Settings;

/// <summary>
/// The connections of MatBiz to other apps (<c>/Settings/Connections</c>, ARCHITECTURE section 6): a placeholder with MatPlatform's Connections area until
/// C-04 draws the page with MatCloud. For the whole installation, so only for an administrator (<see cref="BizActor.IsAdmin"/>); everyone else gets 403.
/// </summary>
public sealed class ConnectionsModel(IBizHost host) : PageModel
{
    public IActionResult OnGet() => host.Actor.IsAdmin ? Page() : StatusCode(StatusCodes.Status403Forbidden);
}
