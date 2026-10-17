using System.ComponentModel.DataAnnotations;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Web.Pages.Admin.ApiKeys;

/// <summary>Makes an API key for the active tenant with the rights it needs; the key is shown once.</summary>
public sealed class CreateModel(ApiKeyService keys, ModuleRegistry registry, IPlatformContext platform, TimeProvider clock, IAuditLog audit) : PageModelBase
{
    public sealed class InputModel
    {
        [Required(ErrorMessage = "Bitte gib einen Namen ein.")]
        [StringLength(100, ErrorMessage = "Höchstens 100 Zeichen.")]
        [Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Display(Name = "Läuft ab")]
        public bool Expires { get; set; } = true;

        [Range(1, 3650, ErrorMessage = "Zwischen 1 und 3650 Tagen.")]
        [Display(Name = "Gültig (Tage)")]
        public int Days { get; set; } = 365;

        public List<string> Permissions { get; set; } = [];
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? CreatedKey { get; private set; }

    public List<(string Module, List<SelectListItem> Items, Dictionary<string, string> Hints)> Groups { get; } = [];

    public IActionResult OnGet()
    {
        if (platform.TenantId is null)
        {
            FlashError("Wähle zuerst einen Mandanten: ein Schlüssel gehört zu einem Mandanten.");
            return RedirectToPage("/Admin/ApiKeys/Index");
        }

        Prepare();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var known = Input.Permissions.Where(p => registry.Permission(p) is not null).ToList();
        if (known.Count == 0)
        {
            ModelState.AddModelError("Input.Permissions", "Bitte wähle mindestens ein Recht.");
        }

        if (!ModelState.IsValid || platform.TenantId is null)
        {
            Prepare();
            return Page();
        }

        var expires = Input.Expires ? clock.GetUtcNow().UtcDateTime.AddDays(Input.Days) : (DateTime?)null;
        var (key, plain) = await keys.CreateAsync(Input.Name, known, expires, ct: ct);
        await audit.WriteAsync("apikey.created", "ApiKey", key.Id, $"{key.Name}: {string.Join(", ", key.Permissions)}", ct);
        CreatedKey = plain;
        Prepare();
        return Page();
    }

    private void Prepare()
    {
        Head("Neuer API-Schlüssel", $"Für den Mandanten {platform.TenantName}.", ("Administration", null), ("API-Schlüssel", "/Admin/ApiKeys"), ("Neu", null));
        foreach (var module in registry.Modules.Where(m => m.Description.Permissions.Count > 0))
        {
            var items = module.Description.Permissions.Select(p => new SelectListItem(p.Label, p.Key, Input.Permissions.Contains(p.Key))).ToList();
            var hints = module.Description.Permissions.ToDictionary(p => p.Key, p => p.Key + (p.Description is null ? "" : " · " + p.Description));
            Groups.Add((module.Module.Name, items, hints));
        }
    }
}
