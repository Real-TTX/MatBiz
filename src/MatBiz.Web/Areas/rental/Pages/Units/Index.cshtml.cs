using MatBiz.Contracts.Rental;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Units;

/// <summary>What can be rented out (<c>/rental/Units</c>), with its prices and what is free today.</summary>
[RequireRight(RentalModule.Read)]
public sealed class IndexModel(RentalUnitService units, SavedViewService views, IBizHost host) : RentalPageModel(host)
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<RentalUnitDto> List { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await units.ListDefinitionAsync();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await units.ListAsync(state.Request, ct), RentalModule.UnitPages);
        return Page();
    }
}
