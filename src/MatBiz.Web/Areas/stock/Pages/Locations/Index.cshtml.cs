using MatBiz.Contracts.Stock;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Stock.Pages.Locations;

/// <summary>The locations of the company, those out of use at the end.</summary>
[RequireRight(StockModule.Read)]
public sealed class IndexModel(LocationService locations) : PageModel
{
    public IReadOnlyList<LocationDto> Locations { get; private set; } = [];

    public bool CanManage => locations.CanManage;

    public async Task OnGetAsync(CancellationToken ct) => Locations = await locations.ListAsync(all: true, ct);
}
