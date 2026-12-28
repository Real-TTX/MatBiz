using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages.Bins;

/// <summary>The storage bins (<c>/pricelists/Bins</c>); 404 while the module stock is off.</summary>
[RequireRight(PricelistRights.Read)]
public sealed class IndexModel(BinService bins, SavedViewService views, IBizHost host) : PricelistsPage(host)
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<BinDto> List { get; private set; } = null!;

    public bool CanWrite => bins.CanWrite;

    /// <summary>Whether there is a location a bin could be in.</summary>
    public bool HasLocations { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!bins.Available)
        {
            return NotFound();
        }

        HasLocations = (await bins.LocationsAsync(ct)).Count > 0;
        var definition = await bins.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await bins.ListAsync(state.Request, ct), PricelistsModule.BinsPage);
        return Page();
    }
}
