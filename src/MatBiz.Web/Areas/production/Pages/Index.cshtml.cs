using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages;

/// <summary>The production orders (<c>/production</c>), the newest first, with the fixed views of their states before the saved ones.</summary>
[RequireRight(ProductionModule.Read)]
public sealed class IndexModel(ProductionOrderService orders, SavedViewService views, IItemReader items, IBizHost host) : ProductionPage(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<ProductionOrderDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = orders.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        if (Guid.TryParse(state.Request.Filters.GetValueOrDefault(ProductionLists.ItemFilter), out var item))
        {
            // the filter by article is offered only for the one the address names
            definition = orders.ListDefinition((item, (await items.FindAsync(item, ct))?.Name ?? Text.T("production.Item.Gone")));
        }
        else
        {
            definition = definition with { Filters = [.. definition.Filters.Where(f => f.Options.Count > 0)] };
        }

        List = ListViews.Page(definition, state, await orders.ListAsync(state.Request, ct), ProductionModule.Pages);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, await orders.SummaryAsync(null, ct)) };
        return Page();
    }

    private static List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, ProductionSummaryDto summary)
    {
        var request = state.Request;
        var only = state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == 1 ? request.Filters.GetValueOrDefault(ProductionLists.StatusFilter) : null;
        ViewTab Fixed(string status, int? count, bool alert = false) => new(
            Text.T("production.Filter.Status." + status),
            $"{ProductionModule.Pages}?{ProductionLists.StatusFilter}={status}&{ListAddress.View}={ListAddress.NoView}",
            only == status,
            Count: count,
            Alert: alert);
        return
        [
            tabs[0],
            Fixed(ProductionLists.Planned, summary.Planned),
            Fixed(ProductionLists.Started, summary.Started),
            Fixed(ProductionLists.Overdue, summary.Overdue, alert: true),
            Fixed(ProductionLists.Completed, null),
            .. tabs.Skip(1),
        ];
    }
}
