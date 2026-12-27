using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages.Measurements;

/// <summary>The sheets of measurements of every site (<c>/site/Measurements</c>), the newest first.</summary>
[RequireRight(SiteModule.Read)]
public sealed class IndexModel(MeasurementService sheets, SavedViewService views, IBizHost host) : SitePageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<MeasurementDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>The site the address names: a new sheet is one of it.</summary>
    public Guid? SiteId { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await sheets.ListDefinitionAsync(null, ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = SiteChoices.Offered(await sheets.ListDefinitionAsync(state.Request, ct), state.Request, MeasurementList.SiteFilter);
        List = ListViews.Page(definition, state, await sheets.ListAsync(state.Request, ct), SiteModule.SheetPages);
        SiteId = Guid.TryParse(state.Request.Filters.GetValueOrDefault(MeasurementList.SiteFilter), out var site) ? site : null;
        Views = List.Views with
        {
            Tabs =
            [
                List.Views.Tabs[0],
                SiteChoices.View(SiteModule.SheetPages, "drafts", state, null, false, (MeasurementList.StatusFilter, nameof(MeasurementStatus.Draft))),
                .. List.Views.Tabs.Skip(1),
            ],
        };
        return Page();
    }
}
