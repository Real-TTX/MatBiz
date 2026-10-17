using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Admin.Modules;

/// <summary>
/// The settings of a module, drawn from what it declared: the global values, and on a second tab the values of the active tenant (only the settings of
/// the scope Tenant; an empty field there means "the global value"). Checked on the server against the definitions before anything is written.
/// </summary>
public sealed class SettingsModel(ModuleRegistry registry, SettingsService settings, IPlatformContext platform) : PageModelBase
{
    public const string FieldPrefix = "s_";

    public const string ClearPrefix = "c_";

    [BindProperty(SupportsGet = true)]
    public string Id { get; set; } = "";

    [BindProperty(SupportsGet = true)]
    public string Level { get; set; } = "global";

    public RegisteredModule Module { get; private set; } = null!;

    public bool IsTenantLevel => Level == "tenant";

    public IReadOnlyList<SettingDefinition> Definitions { get; private set; } = [];

    public IReadOnlyDictionary<string, string?> Values { get; private set; } = new Dictionary<string, string?>();

    public IReadOnlyDictionary<string, string?> GlobalValues { get; private set; } = new Dictionary<string, string?>();

    public bool HasTenantSettings { get; private set; }

    public LinkTabsModel Tabs { get; private set; } = null!;

    public IActionResult OnGet() => Load() ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!Load())
        {
            return NotFound();
        }

        if (IsTenantLevel && platform.TenantId is null)
        {
            FlashError("Wähle zuerst einen Mandanten.");
            return RedirectToPage(new { id = Id, level = "global" });
        }

        var posted = Definitions.ToDictionary(d => d.Key, d => (string?)Request.Form[FieldPrefix + d.Key].ToString(), StringComparer.Ordinal);
        var clear = Definitions.Where(d => Request.Form[ClearPrefix + d.Key] == "true").Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        var errors = await settings.SaveAsync(Id, IsTenantLevel ? platform.TenantId : null, posted, clear, ct);
        if (errors.Count > 0)
        {
            foreach (var (key, message) in errors)
            {
                ModelState.AddModelError(FieldPrefix + key, message);
            }

            return Page();
        }

        Flash("Die Einstellungen sind gespeichert.");
        return RedirectToPage(new { id = Id, level = Level });
    }

    private bool Load()
    {
        if (registry.Find(Id) is not { } module || module.Description.Settings.Count == 0)
        {
            return false;
        }

        Module = module;
        Level = Level == "tenant" ? "tenant" : "global";
        var all = settings.Definitions(Id);
        HasTenantSettings = all.Any(d => d.Scope == SettingScope.Tenant);
        if (!HasTenantSettings)
        {
            Level = "global";
        }

        Definitions = IsTenantLevel ? [.. all.Where(d => d.Scope == SettingScope.Tenant)] : all;
        GlobalValues = settings.FormValues(Id, null);
        Values = IsTenantLevel ? settings.FormValues(Id, platform.TenantId) : GlobalValues;
        Head($"Einstellungen: {module.Module.Name}", IsTenantLevel ? $"Eigene Werte des Mandanten {platform.TenantName}. Leer: der globale Wert gilt." : "Für die ganze Installation.",
            ("Administration", null), ("Module", "/Admin/Modules"), (module.Module.Name, null));
        Tabs = new LinkTabsModel("Ebene der Einstellungen",
        [
            new LinkTab("global", "Global", $"/Admin/Modules/Settings?id={Id}&level=global", "globe"),
            new LinkTab("tenant", platform.TenantName ?? "Mandant", $"/Admin/Modules/Settings?id={Id}&level=tenant", "building"),
        ], Level);
        return true;
    }
}
