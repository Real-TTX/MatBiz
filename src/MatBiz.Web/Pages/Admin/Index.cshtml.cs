using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Admin;

/// <summary>The administration has no page of its own: its start is the system page.</summary>
public sealed class IndexModel : PageModelBase
{
    public IActionResult OnGet() => RedirectToPage("/Admin/System");
}
