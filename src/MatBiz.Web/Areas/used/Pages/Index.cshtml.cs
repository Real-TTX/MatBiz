using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Used;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Used;
using MatBiz.Used.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Areas.Used.Pages;

/// <summary>The used goods (<c>/used</c>): what is there and what was sold, with condition and serial number, and the purchase price for whoever may see it.</summary>
[RequireRight(UsedRights.Read)]
public sealed class IndexModel(UsedItemService pieces, SavedViewService views, ITransfers transfers, IBizHost host) : UsedPage(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<UsedItemDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>The currency of the purchase prices.</summary>
    public string Currency { get; private set; } = string.Empty;

    /// <summary>Whether the page of the import opens for the person.</summary>
    public bool CanImport => pieces.CanWrite && host.Actor.Has(KernelRights.TransferImport);

    public async Task OnGetAsync(CancellationToken ct)
    {
        Currency = await pieces.CurrencyAsync(ct);
        var definition = await pieces.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var result = await pieces.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, UsedModule.Pages, await ListExport.HrefAsync(transfers, UsedItemList.Id, state.Request, ct));
        Views = List.Views with { Tabs = [List.Views.Tabs[0] with { Count = result.Total }, Fixed(state, UsedItemStatus.Available), Fixed(state, UsedItemStatus.Sold), .. List.Views.Tabs.Skip(1)] };
    }

    private static ViewTab Fixed(ListViewState state, UsedItemStatus status)
    {
        var request = state.Request;
        var only = state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == 1 ? request.Filters.GetValueOrDefault(UsedItemList.StatusFilter) : null;
        return new ViewTab(
            Text.T("used.Status." + status), $"{UsedModule.Pages}?{UsedItemList.StatusFilter}={status}&{ListAddress.View}={ListAddress.NoView}", only == status.ToString());
    }
}
