using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Transfer;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Purchasing.Pages.Conditions;

/// <summary>What items cost at the suppliers (<c>/purchasing/Conditions</c>), as a list (K-12) with its export.</summary>
[RequireRight(PurchasingModule.Read)]
public sealed class IndexModel(ConditionService conditions, SavedViewService views, ITransfers transfers) : PageModel
{
    public ListPage<SupplierConditionDto> List { get; private set; } = null!;

    public bool CanManage => conditions.CanManage;

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await conditions.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var result = await conditions.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, "/purchasing/Conditions", await ListExport.HrefAsync(transfers, definition.Id, state.Request, ct));
    }
}
