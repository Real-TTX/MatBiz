using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Admin;

/// <summary>
/// The rights of the role "Benutzer", by module: what each module declared as default, and what an administrator changed. Administrators have every
/// right; "Anonym" has none (a share link shows one record without rights); API keys have the rights they were made with.
/// </summary>
public sealed class PermissionsModel(PermissionService permissions, IAuditLog audit) : PageModelBase
{
    public IReadOnlyList<PermissionService.PermissionRow> Rows { get; private set; } = [];

    [BindProperty]
    public List<string> Granted { get; set; } = [];

    public void OnGet() => Load();

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var changed = new List<string>();
        foreach (var row in permissions.Matrix(PlatformRole.User))
        {
            var wanted = Granted.Contains(row.Definition.Key, StringComparer.Ordinal);
            if (wanted != row.Granted)
            {
                await permissions.SetAsync(PlatformRole.User, row.Definition.Key, wanted, ct);
                changed.Add((wanted ? "+" : "-") + row.Definition.Key);
            }
        }

        if (changed.Count > 0)
        {
            await audit.WriteAsync("permissions.changed", "RolePermission", null, "Benutzer: " + string.Join(", ", changed), ct);
        }

        Flash(changed.Count == 0 ? "Nichts geändert." : $"{Ui.Plural(changed.Count, "Recht", "Rechte")} geändert. Es gilt ab sofort.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostResetAsync(CancellationToken ct)
    {
        foreach (var row in permissions.Matrix(PlatformRole.User).Where(r => !r.IsDefault))
        {
            await permissions.SetAsync(PlatformRole.User, row.Definition.Key, row.Definition.DefaultRoles.Contains(PlatformRole.User), ct);
        }

        await audit.WriteAsync("permissions.reset", "RolePermission", null, "Benutzer: Standard der Module", ct);
        Flash("Die Rechte der Benutzer sind wieder auf dem Standard der Module.");
        return RedirectToPage();
    }

    private void Load()
    {
        Head("Rechte", "Was die Rolle Benutzer darf. Administratoren dürfen alles, Anonym (Freigabelink) nichts außer der freigegebenen Seite.",
            ("Administration", null), ("Rechte", null));
        Rows = permissions.Matrix(PlatformRole.User);
    }
}
