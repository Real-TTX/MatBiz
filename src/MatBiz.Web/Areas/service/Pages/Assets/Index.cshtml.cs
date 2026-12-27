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

namespace MatBiz.Web.Areas.Service.Pages.Assets;

/// <summary>
/// The installations (<c>/service/Assets</c>), the next maintenance first, with the fixed views "Einzuplanen" and "Fällig" before the saved ones. <c>?handler=Pick&amp;q=</c> offers those that are
/// looked after to a picker.
/// </summary>
[RequireRight(ServiceModule.Read)]
public sealed class IndexModel(AssetService assets, ServiceOrderService orders, SavedViewService views, IBizHost host) : ServicePageModel(host)
{
    private const int PickSize = 20;

    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<AssetDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What is due, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await assets.ListDefinitionAsync(null, ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = ServiceChoices.Offered(await assets.ListDefinitionAsync(state.Request, ct), state.Request, AssetList.ContactFilter);
        List = ListViews.Page(definition, state, await assets.ListAsync(state.Request, ct), ServiceModule.AssetPages);
        var summary = await orders.SummaryAsync(ct);
        var tabs = List.Views.Tabs;
        Views = List.Views with
        {
            Tabs =
            [
                tabs[0],
                ServiceChoices.View(ServiceModule.AssetPages, "unplanned", state, summary.Due, summary.Overdue > 0, (AssetList.MaintenanceFilter, AssetList.Unplanned)),
                ServiceChoices.View(ServiceModule.AssetPages, "due", state, null, false, (AssetList.MaintenanceFilter, AssetList.Due)),
                .. tabs.Skip(1),
            ],
        };
        Sub = summary.Due switch
        {
            0 => Text.T("service.Assets.Sub.None"),
            1 => Text.T("service.Assets.Sub.One"),
            var due => Text.T("service.Assets.Sub", due),
        };
        return Page();
    }

    public async Task<IActionResult> OnGetPickAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        var found = await assets.ListAsync(
            new ListRequest { Search = q, Sort = "name", Page = Math.Max(1, page ?? 1), PageSize = PickSize, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [AssetList.StateFilter] = AssetList.Active } }, ct);
        return new JsonResult(new
        {
            items = found.Items.Select(a => new { value = a.Id.ToString("D"), name = a.Number + " \u00b7 " + a.Name, description = a.ContactName }),
            more = found.Page * found.PageSize < found.Matching,
        });
    }
}
