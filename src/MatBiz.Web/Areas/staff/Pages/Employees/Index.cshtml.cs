using MatBiz.Contracts.Staff;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Staff.Pages.Employees;

/// <summary>
/// The employees as a list (<c>/staff/Employees</c>, K-12): search over name, number, position and department, the filters state and department
/// (and the custom fields), saved views, the pager. "Anlegen" for whoever may manage.
/// </summary>
[RequireRight(StaffModule.Read)]
public sealed class IndexModel(EmployeeService employees, SavedViewService views, IBizHost host) : PageModel
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<EmployeeDto> List { get; private set; } = null!;

    /// <summary>Whether the one who acts may create and change employees.</summary>
    public bool CanManage => host.Actor.Has(StaffModule.Manage);

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await employees.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var result = await employees.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, StaffPaths.Employees);
    }
}
