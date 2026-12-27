using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages;

/// <summary>The construction sites (<c>/site</c>) with how far they are, what is billed and what comes next.</summary>
[RequireRight(SiteModule.Read)]
public sealed class IndexModel(SiteService sites, SiteBillingService billing, SavedViewService views, IBizHost host) : SitePageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<SiteDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What runs, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    /// <summary>Whether the one who acts may bill sites.</summary>
    public bool MayBill => billing.MayBill;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await sites.ListDefinitionAsync(null, ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = SiteChoices.Offered(await sites.ListDefinitionAsync(state.Request, ct), state.Request, SiteList.ContactFilter);
        List = ListViews.Page(definition, state, await sites.ListAsync(state.Request, ct), SiteModule.SitePages);
        var (running, accepted) = await sites.SummaryAsync(ct);
        Views = List.Views with
        {
            Tabs =
            [
                List.Views.Tabs[0],
                SiteChoices.View(SiteModule.SitePages, "open", state, null, false, (SiteList.StatusFilter, SiteList.Open)),
                SiteChoices.View(SiteModule.SitePages, "mine", state, null, false, (SiteList.StatusFilter, SiteList.Open), (SiteList.ManagerFilter, SiteList.Mine)),
                SiteChoices.View(SiteModule.SitePages, "accepted", state, accepted, false, (SiteList.StatusFilter, nameof(SiteStatus.Accepted))),
                .. List.Views.Tabs.Skip(1),
            ],
        };
        Sub = Text.T("site.Sites.Sub", running);
        return Page();
    }
}
