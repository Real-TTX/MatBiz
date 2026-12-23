using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Lists;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Stock.Pages.Stocktakes;

/// <summary>The stocktakes of the company, the latest first.</summary>
[RequireRight(StockModule.Read)]
public sealed class IndexModel(StocktakeService stocktakes, SavedViewService views) : PageModel
{
    public ListPage<StocktakeDto> List { get; private set; } = null!;

    public bool CanBook => stocktakes.CanBook;

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await stocktakes.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await stocktakes.ListAsync(state.Request, ct), "/stock/Stocktakes");
    }
}
