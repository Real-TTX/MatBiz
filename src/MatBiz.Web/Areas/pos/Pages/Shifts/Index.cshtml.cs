using MatBiz.Contracts.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Pos;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages.Shifts;

/// <summary>The shifts of the tills and their closings (<c>/pos/Shifts</c>), the newest first.</summary>
[RequireRight(PosRights.Read)]
public sealed class IndexModel(ShiftService shifts, SavedViewService views, IBizHost host) : PosPage(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<PosShiftDto> List { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await shifts.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await shifts.ListAsync(state.Request, ct), PosModule.ShiftsPage);
        return Page();
    }
}
