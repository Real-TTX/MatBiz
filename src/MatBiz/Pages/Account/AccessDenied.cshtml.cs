using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// "Kein Zugang" (C-02): where MatIdentity sends a person MatBiz refused (no address, an account switched off, deleted or linked to another
/// person). One sentence and the way to the local form.
/// </summary>
[AllowAnonymous]
internal sealed class AccessDeniedModel : AccountPageModel
{
    public IActionResult OnGet() => Page();
}
