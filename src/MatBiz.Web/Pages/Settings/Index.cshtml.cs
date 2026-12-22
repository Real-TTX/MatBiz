using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Settings;
using MatBiz.Web.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages.Settings;

/// <summary>
/// The page "Settings" (<c>/Settings</c>): every page of the administration the actor may open, in the groups company, modules, data and
/// technical; a list of links, no form. An entry without its right or without its page does not show; who sees none gets 403.
/// </summary>
public sealed class IndexModel(SettingsDirectory directory, EndpointDataSource endpoints) : PageModel
{
    /// <summary>The groups with their entries.</summary>
    public IReadOnlyList<SettingsGroupDto> Groups { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Groups = SettingsPages.Existing(await directory.EntriesAsync(ct), endpoints);
        return Groups.Count == 0 ? StatusCode(StatusCodes.Status403Forbidden) : Page();
    }
}
