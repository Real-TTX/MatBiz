using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking.Pages.Batches;

/// <summary>The batches (<c>/tracking/Batches</c>), what expires first first, with the fixed views of their state before the saved ones.</summary>
[RequireRight(TrackingRights.Read)]
public sealed class IndexModel(BatchService batches, AssignmentService assignments, SavedViewService views, IBizHost host) : TrackingPage(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<BatchDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    public TrackingTabs Tabs { get; private set; } = null!;

    /// <summary>Whether a batch can be made by hand: some item has batches.</summary>
    public bool CanCreate { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await batches.ListDefinitionAsync(ct: ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = Guid.TryParse(state.Request.Filters.GetValueOrDefault(TrackingLists.ItemFilter), out var item)
            ? await batches.ListDefinitionAsync(item, ct)
            : definition with { Filters = [.. definition.Filters.Where(f => f.Options.Count > 0)] };
        List = ListViews.Page(definition, state, await batches.ListAsync(state.Request, ct), TrackingModule.BatchPage);
        var summary = await batches.SummaryAsync(ct);
        CanCreate = CanWrite && summary.Tracked > 0;
        Tabs = new TrackingTabs("Batches", (await assignments.OpenAsync(ct: ct)).Total, summary.Expired + summary.Expiring);

        var request = state.Request;
        var only = state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == 1 ? request.Filters.GetValueOrDefault(TrackingLists.StateFilter) : null;
        ViewTab Fixed(string name, int? count = null, bool alert = false) => new(
            Text.T("tracking.Batches.State." + name), $"{TrackingModule.BatchPage}?{TrackingLists.StateFilter}={name}&{ListAddress.View}={ListAddress.NoView}", only == name, Count: count, Alert: alert);
        Views = List.Views with
        {
            Tabs = [List.Views.Tabs[0], Fixed(TrackingLists.Stocked), Fixed(TrackingLists.Blocked, summary.Blocked, alert: true), Fixed(TrackingLists.Empty), .. List.Views.Tabs.Skip(1)],
        };
        return Page();
    }
}
