using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>The price lists (<c>/pricelists</c>).</summary>
[RequireRight(PricelistRights.Read)]
public sealed class IndexModel(PriceListService lists, SavedViewService views, IBizHost host) : PricelistsPage(host)
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<PriceListDto> List { get; private set; } = null!;

    public bool CanWrite => lists.CanWrite;

    /// <summary>Whether the page of the import opens for the actor.</summary>
    public bool CanImport => CanWrite && Has(KernelRights.TransferImport);

    public string PageLanguage => Language;

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await lists.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await lists.ListAsync(state.Request, ct), PricelistsModule.Pages);
    }
}
