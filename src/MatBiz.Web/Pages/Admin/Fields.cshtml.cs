using System.ComponentModel.DataAnnotations;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin;

/// <summary>
/// The custom fields of a kind of record (<c>?type=crm.customer</c>): the list, and the form to add or change one. The key and the type stay once a field
/// exists (the values in the records depend on them); a field is switched off instead of deleted, and keeps its values.
/// </summary>
public sealed class FieldsModel(PlatformDbContext db, ModuleRegistry registry, IPlatformContext platform) : PageModelBase
{
    public const string NewList = "(neu)";

    public sealed class InputModel
    {
        [Display(Name = "Bezeichnung")] public string Label { get; set; } = "";
        [Display(Name = "Schlüssel")] public string? Key { get; set; }
        [Display(Name = "Art")] public CustomFieldType Type { get; set; }
        [Display(Name = "Abschnitt")] public string? Section { get; set; }
        [Display(Name = "Reihenfolge")] public int SortOrder { get; set; }
        [Display(Name = "Pflichtfeld")] public bool Required { get; set; }
        [Display(Name = "Werteliste")] public string? LookupKey { get; set; }
        [Display(Name = "Verweis auf")] public string? ReferenceType { get; set; }
        [Display(Name = "Hinweis")] public string? Hint { get; set; }
        [Display(Name = "Aktiv")] public bool Active { get; set; } = true;
    }

    [BindProperty(SupportsGet = true)]
    public string? Type { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public List<SelectListItem> Targets { get; private set; } = [];

    public string? TargetLabel { get; private set; }

    public List<CustomField> Fields { get; private set; } = [];

    public List<SelectListItem> Types { get; } = Options.Of<CustomFieldType>(TypeLabel);

    public List<SelectListItem> Lists { get; private set; } = [];

    public List<SelectListItem> RecordTypes { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        if (Type is not null && TargetLabel is null)
        {
            return NotFound();
        }

        if (Id is { } id)
        {
            if (Fields.FirstOrDefault(f => f.Id == id) is not { } f)
            {
                return NotFound();
            }

            Input = new InputModel
            {
                Label = f.Label, Key = f.Key, Type = f.Type, Section = f.Section, SortOrder = f.SortOrder, Required = f.Required, LookupKey = f.LookupKey,
                ReferenceType = f.ReferenceType, Hint = f.Hint, Active = f.Active,
            };
        }
        else
        {
            Input.SortOrder = Fields.Count == 0 ? 10 : Fields.Max(f => f.SortOrder) + 10;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAsync();
        if (Type is null || TargetLabel is null)
        {
            return NotFound();
        }

        var field = Id is { } id ? Fields.FirstOrDefault(f => f.Id == id) : null;
        if (Id is not null && field is null)
        {
            return NotFound();
        }

        var label = Input.Label?.Trim() ?? "";
        var key = field?.Key ?? (string.IsNullOrWhiteSpace(Input.Key) ? Lookups.KeyOf(label) : Input.Key.Trim().ToLowerInvariant());
        var type = field?.Type ?? Input.Type;
        if (label.Length is 0 or > 200)
        {
            ModelState.AddModelError("Input.Label", "Bitte gib eine Bezeichnung ein (höchstens 200 Zeichen).");
        }

        if (field is null && !Lookups.KeyPattern().IsMatch(key))
        {
            ModelState.AddModelError("Input.Key", "Nur Kleinbuchstaben, Ziffern, - und _ (höchstens 60 Zeichen).");
        }
        else if (field is null && Fields.Any(f => f.Key == key))
        {
            ModelState.AddModelError("Input.Key", $"Den Schlüssel „{key}“ gibt es für {TargetLabel} schon.");
        }

        var lookupKey = type is CustomFieldType.Select or CustomFieldType.MultiSelect ? Input.LookupKey : null;
        if (lookupKey == NewList)
        {
            lookupKey = "custom." + key;
        }
        else if (type is CustomFieldType.Select or CustomFieldType.MultiSelect && (lookupKey is null || Lists.All(l => l.Value != lookupKey)))
        {
            ModelState.AddModelError("Input.LookupKey", "Bitte wähle eine Werteliste (oder eine neue).");
        }

        var referenceType = type == CustomFieldType.Reference ? Input.ReferenceType : null;
        if (type == CustomFieldType.Reference && (referenceType is null || registry.RecordPage(referenceType) is null))
        {
            ModelState.AddModelError("Input.ReferenceType", "Bitte wähle, worauf das Feld verweist.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (field is null)
        {
            field = new CustomField { RecordType = Type, Key = key, Type = type };
            db.CustomField.Add(field);
        }

        field.Label = label;
        field.Section = string.IsNullOrWhiteSpace(Input.Section) ? null : Input.Section.Trim() is { Length: > 100 } s ? s[..100] : Input.Section.Trim();
        field.SortOrder = Input.SortOrder;
        field.Required = Input.Required && type != CustomFieldType.Bool;
        field.LookupKey = lookupKey;
        field.ReferenceType = referenceType;
        field.Hint = string.IsNullOrWhiteSpace(Input.Hint) ? null : Input.Hint.Trim() is { Length: > 300 } h ? h[..300] : Input.Hint.Trim();
        field.Active = Input.Active;
        await db.SaveChangesAsync(HttpContext.RequestAborted);
        Flash(lookupKey is not null && lookupKey.StartsWith("custom.", StringComparison.Ordinal) && Input.LookupKey == NewList
            ? "Das Feld ist gespeichert. Trage jetzt die Werte seiner Liste ein." : "Das Feld ist gespeichert.");
        return Redirect(Input.LookupKey == NewList ? $"/Admin/Lookups?list={Uri.EscapeDataString(lookupKey!)}" : $"/Admin/Fields?type={Uri.EscapeDataString(Type)}");
    }

    public static string TypeLabel(CustomFieldType type) => type switch
    {
        CustomFieldType.Text => "Text",
        CustomFieldType.LongText => "Langer Text",
        CustomFieldType.Number => "Zahl",
        CustomFieldType.Date => "Datum",
        CustomFieldType.Bool => "Ja/Nein",
        CustomFieldType.Select => "Auswahl",
        CustomFieldType.MultiSelect => "Mehrfachauswahl",
        _ => "Verweis auf Datensatz",
    };

    public string? ListLabel(string? key) => key is null ? null : Lists.FirstOrDefault(l => l.Value == key)?.Text ?? key;

    public string? RecordLabel(string? type) => registry.RecordPage(type)?.Label;

    private async Task LoadAsync()
    {
        var ct = HttpContext.RequestAborted;
        var targets = registry.FieldTargets.Where(t => registry.IsEnabled(t.ModuleId, platform.TenantId)).ToList();
        Targets = [.. targets.Select(t => new SelectListItem($"{t.Label} ({registry.Modules.First(m => m.Id == t.ModuleId).Module.Name})", t.Type))];
        TargetLabel = targets.FirstOrDefault(t => t.Type == Type)?.Label;
        if (TargetLabel is not null)
        {
            Fields = await db.CustomField.Where(f => f.RecordType == Type).OrderBy(f => f.Section ?? "").ThenBy(f => f.SortOrder).ToListAsync(ct);
        }

        var own = await db.CustomField.Where(f => f.LookupKey != null && f.LookupKey.StartsWith("custom.")).Select(f => new { f.LookupKey, f.Label }).ToListAsync(ct);
        Lists = [new SelectListItem("Neue eigene Liste", NewList),
            .. registry.Lookups.Where(l => registry.IsEnabled(l.ModuleId, platform.TenantId)).Select(l => new SelectListItem(l.Label, l.Key)),
            .. own.DistinctBy(o => o.LookupKey).Select(o => new SelectListItem($"{o.Label} (eigene Liste)", o.LookupKey))];
        RecordTypes = [.. registry.Modules.Where(m => registry.IsEnabled(m.Id, platform.TenantId)).SelectMany(m => m.Description.RecordPages)
            .Where(p => registry.Modules.First(m => m.Id == p.ModuleId).Description.SearchProviders.Count > 0)
            .OrderBy(p => p.Label).Select(p => new SelectListItem(p.Label, p.Type))];
        var title = TargetLabel is null ? "Eigene Felder" : $"Eigene Felder: {TargetLabel}";
        Head(title, TargetLabel is null ? "Zusätzliche Felder für Datensätze der Module im Mandanten " + platform.TenantName : Type,
            ("Administration", null), ("Eigene Felder", TargetLabel is null ? null : "/Admin/Fields"));
        ViewData["ActiveHref"] = "/Admin/Fields";
    }
}
