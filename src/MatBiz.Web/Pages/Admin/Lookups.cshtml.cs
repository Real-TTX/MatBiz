using System.Globalization;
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
/// The value lists of the tenant: the lists the modules bring and the own lists of custom fields (<c>custom.*</c>). Values are renamed, reordered and
/// switched off, never deleted (records keep their key); a new value gets its key from the label.
/// </summary>
public sealed class LookupsModel(PlatformDbContext db, ModuleRegistry registry, Lookups lookups, IPlatformContext platform) : PageModelBase
{
    public sealed class RowModel
    {
        public long? Id { get; set; }

        public string? Key { get; set; }

        public string? Label { get; set; }

        public int SortOrder { get; set; }

        public bool Active { get; set; } = true;
    }

    [BindProperty(SupportsGet = true)]
    public string? List { get; set; }

    [BindProperty]
    public List<RowModel> Rows { get; set; } = [];

    public List<SelectListItem> Lists { get; private set; } = [];

    public string? ListLabel { get; private set; }

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        if (List is not null && ListLabel is null)
        {
            return NotFound();
        }

        if (List is not null)
        {
            Rows = [.. (await lookups.EntriesAsync(db, List, HttpContext.RequestAborted)).OrderBy(e => e.SortOrder).ThenBy(e => e.Label)
                .Select(e => new RowModel { Id = e.Id, Key = e.Key, Label = e.Label, SortOrder = e.SortOrder, Active = e.Active })];
            AddEmptyRows();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAsync();
        if (List is null || ListLabel is null)
        {
            return NotFound();
        }

        var ct = HttpContext.RequestAborted;
        var existing = await lookups.EntriesAsync(db, List, ct);
        var keys = existing.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var row in Rows)
        {
            var label = row.Label?.Trim();
            if (row.Id is { } id)
            {
                if (existing.FirstOrDefault(e => e.Id == id) is not { } entry)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(label))
                {
                    Error = $"Der Wert „{entry.Key}“ braucht eine Bezeichnung (abschalten statt leeren).";
                    break;
                }

                entry.Label = label.Length > 200 ? label[..200] : label;
                entry.SortOrder = row.SortOrder;
                entry.Active = row.Active;
            }
            else if (!string.IsNullOrEmpty(label))
            {
                var key = string.IsNullOrWhiteSpace(row.Key) ? Lookups.KeyOf(label) : row.Key.Trim().ToLowerInvariant();
                if (!Lookups.KeyPattern().IsMatch(key))
                {
                    Error = $"Der Schlüssel „{key}“ ist ungültig: Kleinbuchstaben, Ziffern, - und _, höchstens 60 Zeichen.";
                    break;
                }

                if (!keys.Add(key))
                {
                    Error = $"Den Schlüssel „{key}“ gibt es in dieser Liste schon.";
                    break;
                }

                db.LookupEntry.Add(new LookupEntry
                {
                    ListKey = List, Key = key, Label = label.Length > 200 ? label[..200] : label, SortOrder = row.SortOrder == 0 ? (existing.Count + 1) * 10 : row.SortOrder, Active = row.Active,
                });
            }
        }

        if (Error is not null)
        {
            AddEmptyRows();
            return Page();
        }

        await db.SaveChangesAsync(ct);
        Flash("Die Werteliste ist gespeichert.");
        return Redirect($"/Admin/Lookups?list={Uri.EscapeDataString(List)}");
    }

    private void AddEmptyRows()
    {
        var next = Rows.Count == 0 ? 10 : Rows.Max(r => r.SortOrder) + 10;
        for (var i = 0; i < 3; i++)
        {
            Rows.Add(new RowModel { SortOrder = next + i * 10 });
        }
    }

    private async Task LoadAsync()
    {
        var own = await db.LookupEntry.Where(e => e.ListKey.StartsWith("custom.")).Select(e => e.ListKey).Distinct().ToListAsync(HttpContext.RequestAborted);
        var fieldLists = await db.CustomField.Where(f => f.LookupKey != null && f.LookupKey.StartsWith("custom.")).Select(f => new { f.LookupKey, f.Label }).ToListAsync(HttpContext.RequestAborted);
        var all = registry.Lookups.Where(l => registry.IsEnabled(l.ModuleId, platform.TenantId))
            .Select(l => (l.Key, Label: $"{l.Label} ({registry.Modules.First(m => m.Id == l.ModuleId).Module.Name})"))
            .Concat(own.Union(fieldLists.Select(f => f.LookupKey!)).Select(k => (Key: k, Label: $"{fieldLists.FirstOrDefault(f => f.LookupKey == k)?.Label ?? k[7..]} (eigene Liste)")))
            .DistinctBy(l => l.Key).OrderBy(l => l.Label, StringComparer.CurrentCulture).ToList();
        Lists = [.. all.Select(l => new SelectListItem(l.Label, l.Key))];
        ListLabel = all.FirstOrDefault(l => l.Key == List).Label;
        Head(ListLabel ?? "Wertelisten", ListLabel is null ? "Auswahllisten für Felder (Branche, Kundengruppe …) im Mandanten " + platform.TenantName : List,
            ("Administration", null), ("Wertelisten", ListLabel is null ? null : "/Admin/Lookups"));
        ViewData["ActiveHref"] = "/Admin/Lookups";
    }

    public static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
