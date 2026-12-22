using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company.Roles;

/// <summary>The roles of the company (<c>/Company/Roles</c>): the three default roles and the company's own, with their members.</summary>
[RequireRight(KernelRights.RolesManage)]
public sealed class IndexModel(IBizHost host, RoleService roles) : AccessPageModel(host)
{
    public IReadOnlyList<RoleDto> Roles { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        Roles = await roles.ListAsync(ct);
        return Page();
    }
}
