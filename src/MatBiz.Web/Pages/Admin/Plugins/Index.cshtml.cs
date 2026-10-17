using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Admin.Plugins;

/// <summary>
/// The plugins: what is installed, in which state, and the upload of a new one or of a new version. A package is checked before anything is stored
/// (manifest, platform version, rights and events, and for an assembly plugin the static check of its code).
/// </summary>
public sealed class IndexModel(PluginService plugins, IHostApplicationLifetime lifetime, IAuditLog audit, ILogger<IndexModel> logger) : PageModelBase
{
    public List<Plugin> Plugins { get; private set; } = [];

    public IReadOnlyList<string> UploadErrors { get; private set; } = [];

    public bool RestartPending { get; private set; }

    public string ApiVersion => PlatformInfo.ApiVersionText;

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnPostUploadAsync(IFormFile? package, CancellationToken ct)
    {
        if (package is null || package.Length == 0)
        {
            UploadErrors = ["Bitte wähle ein Paket (.zip) oder ein Manifest (plugin.json)."];
            await LoadAsync(ct);
            return Page();
        }

        await using var stream = package.OpenReadStream();
        var result = await plugins.InstallAsync(stream, package.FileName, ct);
        if (result.Errors.Count > 0)
        {
            UploadErrors = result.Errors;
            await LoadAsync(ct);
            return Page();
        }

        Flash(result.IsUpdate
            ? $"{result.Plugin!.Name} ist auf {result.Plugin.Version} aktualisiert."
            : $"{result.Plugin!.Name} {result.Plugin.Version} ist installiert. Prüfe die Rechte und aktiviere es.");
        return RedirectToPage("/Admin/Plugins/Details", new { id = result.Plugin.PluginId });
    }

    /// <summary>
    /// Restarts the application: the host stops, the container's restart policy (unless-stopped) starts it again and the enabled assembly plugins are
    /// loaded. Outside a container the process just ends.
    /// </summary>
    public async Task<IActionResult> OnPostRestartAsync(CancellationToken ct)
    {
        await audit.WriteAsync("app.restart", null, null, "Neustart für Plugins", ct);
        logger.LogWarning("Restart requested by an administrator");
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            lifetime.StopApplication();
        });
        return RedirectToPage("/Admin/Plugins/Restarting");
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Head("Plugins", "Erweiterungen von Drittanbietern: Backend/UI im Prozess (geprüft) oder Integration außerhalb (Sandbox über die API).",
            ("Administration", null), ("Plugins", null));
        Plugins = await plugins.ListAsync(ct);
        RestartPending = Plugins.Any(p => p.NeedsRestart);
    }
}
