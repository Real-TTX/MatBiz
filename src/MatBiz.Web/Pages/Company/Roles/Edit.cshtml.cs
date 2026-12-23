using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company.Roles;

/// <summary>
/// A role of the company (<c>/Company/Roles/Edit?id=…</c>): name and description, its rights by module (a default role with its default marked
/// and "back to the default"), delete for a role of the company's own without members; without an id a new role.
/// </summary>
[RequireRight(KernelRights.RolesManage)]
public sealed class EditModel(IBizHost host, RoleService roles, IRightCatalog catalog) : AccessPageModel(host)
{
    /// <summary>The role; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Key { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    /// <summary>The revision the form shows.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The role shown; null for a new one.</summary>
    public RoleDto? Role { get; private set; }

    /// <summary>The rights of the company by module.</summary>
    public IReadOnlyList<RightGroupDto> Groups { get; private set; } = [];

    /// <summary>The rights that are checked.</summary>
    public IReadOnlySet<string> Checked { get; private set; } = new HashSet<string>(StringComparer.Ordinal);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        if (Id is { } id)
        {
            if (await roles.GetAsync(id, ct) is not { } role)
            {
                return NotFound();
            }

            Fill(role);
        }

        Groups = catalog.For(Actor.CompanyId);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        try
        {
            var saved = await roles.SaveAsync(new RoleInput { Id = Id, Key = Key, Name = Name, Description = Description }, Revision, ct);
            Flash(Text.T(Id is null ? "rights.Roles.Created" : "rights.Roles.Saved"));
            return Redirect("/Company/Roles/Edit?id=" + saved.Id);
        }
        catch (BizException ex)
        {
            Show(ex);
            return await AgainAsync(ct);
        }
    }

    public async Task<IActionResult> OnPostRightsAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await roles.SetRightsAsync(id, Posted("Right"), Revision, ct);
            Flash(Text.T("rights.Roles.RightsSaved"));
            return Redirect("/Company/Roles/Edit?id=" + id);
        }
        catch (BizException ex)
        {
            // the form of the rights does not carry the other one's fields: that one shows what is stored
            Show(ex);
            var again = await AgainAsync(ct);
            (Name, Description) = (Role?.Name, Role?.Description);
            return again;
        }
    }

    public async Task<IActionResult> OnPostResetAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await roles.ResetAsync(id, ct);
            Flash(Text.T("rights.Matrix.ResetDone"));
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect("/Company/Roles/Edit?id=" + id);
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await roles.DeleteAsync(id, Revision, ct);
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
            return Redirect("/Company/Roles/Edit?id=" + id);
        }

        Flash(Text.T("rights.Roles.Deleted"));
        return Redirect("/Company/Roles");
    }

    private async Task<IActionResult> AgainAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            if (await roles.GetAsync(id, ct) is not { } role)
            {
                return NotFound();
            }

            Role = role;
            Checked = role.Rights.ToHashSet(StringComparer.Ordinal);
        }

        Groups = catalog.For(Actor.CompanyId);
        return Page();
    }

    private void Fill(RoleDto role)
    {
        Role = role;
        (Name, Key, Description, Revision) = (role.Name, role.Key, role.Description, role.Revision);
        Checked = role.Rights.ToHashSet(StringComparer.Ordinal);
    }
}
