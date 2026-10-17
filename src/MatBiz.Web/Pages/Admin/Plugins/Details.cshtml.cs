using System.Globalization;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Web.Pages.Admin.Plugins;

/// <summary>One plugin: its manifest, the rights it asks for, its state, and every step of its life cycle (enable, disable, roll back, uninstall).</summary>
public sealed class DetailsModel(PluginService plugins, ModuleRegistry registry, IPlatformContext platform) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public string Id { get; set; } = "";

    [BindProperty]
    public List<string> Confirmed { get; set; } = [];

    [BindProperty]
    public bool DropData { get; set; }

    public Plugin Plugin { get; private set; } = null!;

    public PluginManifest Manifest { get; private set; } = null!;

    public bool IsLoaded { get; private set; }

    public string? LoadError { get; private set; }

    public List<SelectListItem> Rights { get; private set; } = [];

    public Dictionary<string, string> RightHints { get; private set; } = [];

    public IReadOnlyList<string> Schemas { get; private set; } = [];

    /// <summary>Shown once after a remote plugin was switched on.</summary>
    public PluginSecrets? Secrets { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    public async Task<IActionResult> OnPostEnableAsync(CancellationToken ct)
    {
        var (error, secrets) = await plugins.EnableAsync(Id, Confirmed, platform.TenantId, ct);
        if (error is not null)
        {
            FlashError(error);
            return RedirectToPage(new { id = Id });
        }

        if (secrets is null)
        {
            Flash("Das Plugin ist aktiviert." + (plugins.IsLoaded(Id) ? string.Empty : " Es wird nach einem Neustart geladen."));
            return RedirectToPage(new { id = Id });
        }

        // The key and the secret exist only now, in plain text: they are shown on this answer and never again.
        await LoadAsync(ct);
        Secrets = secrets;
        return Page();
    }

    public async Task<IActionResult> OnPostDisableAsync(CancellationToken ct)
    {
        var error = await plugins.DisableAsync(Id, ct);
        if (error is null)
        {
            Flash("Das Plugin ist deaktiviert." + (plugins.IsLoaded(Id) ? " Es läuft bis zum nächsten Neustart weiter." : string.Empty));
        }
        else
        {
            FlashError(error);
        }

        return RedirectToPage(new { id = Id });
    }

    public async Task<IActionResult> OnPostRollbackAsync(CancellationToken ct)
    {
        var error = await plugins.RollbackAsync(Id, ct);
        if (error is null)
        {
            Flash("Die frühere Version ist wieder installiert.");
        }
        else
        {
            FlashError(error);
        }

        return RedirectToPage(new { id = Id });
    }

    public async Task<IActionResult> OnPostUninstallAsync(CancellationToken ct)
    {
        var error = await plugins.UninstallAsync(Id, DropData, ct);
        if (error is not null)
        {
            FlashError(error);
            return RedirectToPage(new { id = Id });
        }

        Flash("Das Plugin ist entfernt.");
        return RedirectToPage("/Admin/Plugins/Index");
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await plugins.FindAsync(Id, ct) is not { } plugin)
        {
            return false;
        }

        Plugin = plugin;
        Manifest = PluginManifest.Parse(plugin.Manifest);
        IsLoaded = plugins.IsLoaded(plugin.PluginId);
        LoadError = plugins.LoadError(plugin.PluginId);
        Schemas = plugins.PluginSchemas(plugin);
        Rights = [.. plugin.RequestedPermissions.Select(p => new SelectListItem(registry.Permission(p)?.Label ?? p, p, plugin.GrantedPermissions.Contains(p)))];
        RightHints = plugin.RequestedPermissions.ToDictionary(p => p, p => p + (registry.Permission(p) is { } d ? " · " + (registry.Find(d.ModuleId)?.Module.Name ?? d.ModuleId) : " · eigenes Recht des Plugins"));
        Head(plugin.Name, $"{plugin.PluginId} {plugin.Version}" + (plugin.Author is null ? "" : $" · {plugin.Author}"),
            ("Administration", null), ("Plugins", "/Admin/Plugins"), (plugin.Name, null));
        return true;
    }

    public static string Date(DateTime? utc) => utc is null ? "–" : Fmt.Moment(utc);

    public static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);
}
