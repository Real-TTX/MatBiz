using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>The customers with a credit limit or a block, and what of the limit is used (<c>/pricelists/Credit</c>).</summary>
[RequireRight(PricelistRights.Credit)]
public sealed class CreditModel(CreditService credits, IReceivablesReader receivables, SavedViewService views, IBizHost host) : PricelistsPage(host)
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<CreditStateDto> List { get; private set; } = null!;

    /// <summary>Whether the open items are known.</summary>
    public bool PaymentsOn => receivables.Available;

    public string PageLanguage => Language;

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await credits.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await credits.ListAsync(state.Request, ct), PricelistsModule.CreditPage);
    }
}
