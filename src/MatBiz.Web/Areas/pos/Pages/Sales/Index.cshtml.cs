using MatBiz.Contracts.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Transfer;
using MatBiz.Pos;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages.Sales;

/// <summary>The receipts of the tills (<c>/pos/Sales</c>), the newest first.</summary>
[RequireRight(PosRights.Read)]
public sealed class IndexModel(SaleService sales, SavedViewService views, ITransfers transfers, IBizHost host) : PosPage(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<PosSaleListItem> List { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await sales.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await sales.ListAsync(state.Request, ct), PosModule.SalesPage, await ListExport.HrefAsync(transfers, SaleList.Id, state.Request, ct));
        return Page();
    }
}
