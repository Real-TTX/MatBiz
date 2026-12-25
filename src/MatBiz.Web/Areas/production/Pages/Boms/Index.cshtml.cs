using MatBiz.Contracts.Items;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages.Boms;

/// <summary>The bills of materials (<c>/production/Boms</c>). <c>?handler=Items&amp;q=</c> offers goods to the pickers of articles and components.</summary>
[RequireRight(ProductionModule.Read)]
public sealed class IndexModel(BomService boms, SavedViewService views, IItemReader items, IBizHost host) : ProductionPage(host)
{
    /// <summary>The address the pickers ask.</summary>
    public const string ItemSource = "source-url=/production/Boms?handler=Items";

    private const int PickSize = 20;

    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<BomDto> List { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = boms.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await boms.ListAsync(state.Request, ct), ProductionModule.BomsPage);
        return Page();
    }

    public async Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        if (!CanBoms)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var number = Math.Max(1, page ?? 1);
        var found = await items.SearchAsync(q ?? string.Empty, Math.Min((number * PickSize) + 1, 100), ItemKind.Goods, ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize).Select(i => new { value = i.AppId.ToString("D"), name = i.Number + " \u00b7 " + i.Name, description = i.UnitLabel }),
            more = found.Count > number * PickSize,
        });
    }
}
