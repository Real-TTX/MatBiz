using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Service;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Service.Pages.Orders;

/// <summary>The service orders (<c>/service/Orders</c>), the newest first, with the fixed views "Offen", "Meine", "Überfällig" and "Nicht berechnet" before the saved ones.</summary>
[RequireRight(ServiceModule.Read)]
public sealed class IndexModel(ServiceOrderService orders, SavedViewService views, IBizHost host) : ServicePageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<ServiceOrderDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What is open, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await orders.ListDefinitionAsync(null, ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = ServiceChoices.Offered(await orders.ListDefinitionAsync(state.Request, ct), state.Request, OrderList.ContactFilter, OrderList.AssetFilter);
        List = ListViews.Page(definition, state, await orders.ListAsync(state.Request, ct), ServiceModule.OrderPages);
        var summary = await orders.SummaryAsync(ct);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, summary) };
        Sub = summary.Late == 0 ? Text.T("service.Orders.Sub", summary.Open) : Text.T("service.Orders.Sub.Late", summary.Open, summary.Late);
        return Page();
    }

    private static List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, ServiceSummaryDto summary)
    {
        ViewTab Fixed(string name, int count, bool alert, params (string Filter, string Value)[] filters) => ServiceChoices.View(ServiceModule.OrderPages, name, state, count, alert, filters);
        return
        [
            tabs[0],
            Fixed("open", summary.Open, false, (OrderList.StatusFilter, OrderList.Open)),
            Fixed("mine", summary.Mine, false, (OrderList.StatusFilter, OrderList.Open), (OrderList.TechnicianFilter, OrderList.Mine)),
            Fixed("late", summary.Late, true, (OrderList.StatusFilter, OrderList.Late)),
            Fixed("unbilled", summary.Unbilled, false, (OrderList.StatusFilter, OrderList.Unbilled)),
            .. tabs.Skip(1),
        ];
    }
}
