using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Stock;
using MatBiz.Items;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Transfer;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>
/// The stock at a glance (<c>/stock</c>): the figures, the stocks of each item at each location as a list (K-12) and the latest movements.
/// <c>?handler=Items&amp;q=</c> answers the item pickers of the pages that book. What goods are worth only for whoever may see purchase prices.
/// </summary>
[RequireRight(StockModule.Read)]
public sealed class IndexModel(StockService stock, SavedViewService views, ITransfers transfers, IRecordLinks links, IBizHost host) : PageModel
{
    /// <summary>How many movements the page shows.</summary>
    public const int Latest = 8;

    /// <summary>How many items a picker offers at once.</summary>
    public const int PickSize = 20;

    /// <summary>The filter of the list by location.</summary>
    public const string LocationFilter = "location";

    public ListPage<StockRowDto> List { get; private set; } = null!;

    public StockSummaryDto Summary { get; private set; } = null!;

    /// <summary>The latest movements, by the day they count for.</summary>
    public IReadOnlyList<IGrouping<DateOnly, MovementDto>> Movements { get; private set; } = [];

    /// <summary>The code of the location the list shows; null for all of them.</summary>
    public string? Location { get; private set; }

    public bool CanBook => stock.CanBook;

    /// <summary>Whether the person may create items (the way out of an empty stock).</summary>
    public bool CanCreateItems => host.Actor.Has(ItemsModule.Write);

    public IRecordLinks Links => links;

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await stock.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var result = await stock.ListAsync(state.Request, ct);
        Summary = await stock.SummaryAsync(ct);
        Movements = [.. (await stock.MovementsAsync(ListRequest.Default with { PageSize = Latest }, null, ct)).Items.GroupBy(m => m.MovementDate)];
        Location = state.Request.Filters.GetValueOrDefault(LocationFilter);
        List = ListViews.Page(definition, state, result, "/stock", await ListExport.HrefAsync(transfers, definition.Id, state.Request, ct));
    }

    /// <summary>The items a picker offers: number, name or code; how much is there stands below the name.</summary>
    public async Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        var (items, more) = await stock.PickAsync(q, page ?? 1, PickSize, ct);
        return new JsonResult(new
        {
            items = items.Select(i => new { value = i.ItemId.ToString("D"), name = i.ItemNumber + " \u00b7 " + i.ItemName, description = Kernel.Texts.Text.T("stock.Pick.OnHand", StockView.Quantity(i.OnHand, i.Unit)) }),
            more,
        });
    }
}
