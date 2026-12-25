using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Tracking;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking.Pages.Serials;

/// <summary>The serial numbers (<c>/tracking/Serials</c>), the newest first.</summary>
[RequireRight(TrackingRights.Read)]
public sealed class IndexModel(SerialService serials, BatchService batches, AssignmentService assignments, SavedViewService views, IBizHost host) : TrackingPage(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<SerialDto> List { get; private set; } = null!;

    public TrackingTabs Tabs { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await serials.ListDefinitionAsync(ct: ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = Guid.TryParse(state.Request.Filters.GetValueOrDefault(TrackingLists.ItemFilter), out var item)
            ? await serials.ListDefinitionAsync(item, ct)
            : definition with { Filters = [.. definition.Filters.Where(f => f.Options.Count > 0)] };
        List = ListViews.Page(definition, state, await serials.ListAsync(state.Request, ct), TrackingModule.SerialPage);
        var summary = await batches.SummaryAsync(ct);
        Tabs = new TrackingTabs("Serials", (await assignments.OpenAsync(ct: ct)).Total, summary.Expired + summary.Expiring);
        return Page();
    }
}
