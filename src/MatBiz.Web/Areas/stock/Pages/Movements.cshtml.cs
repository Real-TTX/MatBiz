using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>The journal of the stock (<c>/stock/Movements</c>): every movement, the newest first; nothing in it can be changed.</summary>
[RequireRight(StockModule.Read)]
public sealed class MovementsModel(StockService stock, SavedViewService views, IRecordLinks links) : PageModel
{
    public ListPage<MovementDto> List { get; private set; } = null!;

    /// <summary>The currency of the costs.</summary>
    public string Currency { get; private set; } = string.Empty;

    public IRecordLinks Links => links;

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await stock.MovementDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await stock.MovementsAsync(state.Request, null, ct), "/stock/Movements");
        Currency = await stock.CurrencyAsync(ct);
    }
}
