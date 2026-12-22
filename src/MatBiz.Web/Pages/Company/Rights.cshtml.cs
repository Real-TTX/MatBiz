using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>
/// The matrix of rights and roles (<c>/Company/Rights</c>): rows are the rights by module, columns the roles; one form with "Save" below it,
/// the differences from the default marked, "back to the default" per default role. Under 720 px MatUi draws each right as a card with one check per role.
/// A check posts <c>Grant=&lt;role&gt;|&lt;right&gt;</c>, the revision of each role <c>Revision=&lt;role&gt;|&lt;revision&gt;</c>.
/// </summary>
[RequireRight(KernelRights.RolesManage)]
public sealed class RightsModel(IBizHost host, RoleService roles) : AccessPageModel(host)
{
    public RightMatrixDto Matrix { get; private set; } = new([], []);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        Matrix = await roles.MatrixAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        var grants = Posted("Grant").Select(Split).Where(p => p.Role != Guid.Empty).ToList();
        var revisions = Posted("Revision").Select(Split)
            .Where(p => p.Role != Guid.Empty && long.TryParse(p.Value, out _))
            .GroupBy(p => p.Role).ToDictionary(g => g.Key, g => long.Parse(g.First().Value, System.Globalization.CultureInfo.InvariantCulture));
        var matrix = await roles.MatrixAsync(ct);
        var changed = 0;
        try
        {
            foreach (var role in matrix.Roles)
            {
                var wanted = grants.Where(g => g.Role == role.Id).Select(g => g.Value).ToHashSet(StringComparer.Ordinal);
                if (!wanted.SetEquals(role.Rights))
                {
                    await roles.SetRightsAsync(role.Id, wanted, revisions.TryGetValue(role.Id, out var revision) ? revision : null, ct);
                    changed++;
                }
            }
        }
        catch (BizException ex)
        {
            Show(ex);
            Matrix = await roles.MatrixAsync(ct);
            return Page();
        }

        Flash(changed == 0 ? Text.T("rights.Matrix.Unchanged") : Text.T("rights.Matrix.Saved"));
        return Redirect("/Company/Rights");
    }

    public async Task<IActionResult> OnPostResetAsync(Guid role, CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        try
        {
            await roles.ResetAsync(role, ct);
            Flash(Text.T("rights.Matrix.ResetDone"));
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect("/Company/Rights");
    }

    private static (Guid Role, string Value) Split(string posted)
    {
        var bar = posted.IndexOf('|', StringComparison.Ordinal);
        return bar > 0 && Guid.TryParse(posted[..bar], out var role) ? (role, posted[(bar + 1)..]) : (Guid.Empty, string.Empty);
    }
}
