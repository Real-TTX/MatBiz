using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Plugins;

/// <summary>
/// A page of a remote (integration) plugin, shown in a sandboxed frame: its own origin, scripts and forms allowed, but no access to MatBiz (no
/// same-origin, no top navigation, no cookies of MatBiz). What it needs from MatBiz it gets through the REST API with its own key.
/// </summary>
public sealed class ViewModel(PlatformDbContext db, IPlatformContext platform) : PageModelBase
{
    public string FrameUrl { get; private set; } = "";

    public string PageTitle { get; private set; } = "";

    public string PluginName { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(string id, int page, CancellationToken ct)
    {
        var plugin = await db.Plugin.AsNoTracking().FirstOrDefaultAsync(
            p => p.PluginId == id && p.Kind == PluginKind.Remote && p.State == PluginState.Enabled && p.TenantId == platform.TenantId, ct);
        if (plugin?.BaseUrl is null)
        {
            return NotFound();
        }

        var manifest = PluginManifest.Parse(plugin.Manifest);
        if (page < 0 || page >= manifest.Ui.Count)
        {
            return NotFound();
        }

        var ui = manifest.Ui[page];
        FrameUrl = plugin.BaseUrl + ui.Path + (ui.Path.Contains('?') ? "&" : "?") + "tenant=" + platform.TenantId;
        PageTitle = ui.Title;
        PluginName = plugin.Name;
        Head(ui.Title, $"Plugin {plugin.Name} {plugin.Version}", ("Erweiterungen", null), (ui.Title, null));
        ViewData["Width"] = "wide";
        return Page();
    }
}
