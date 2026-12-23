using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.OpenItems;

/// <summary>
/// What the contacts owe and what the company owes them (<c>/payments/OpenItems</c>): the oldest due first, with the fixed views "Überfällig", "Guthaben" and
/// "Erledigt" before the saved ones. A row leads to its document with everything booked on it.
/// </summary>
[RequireRight(PaymentsModule.Read)]
public sealed class IndexModel(OpenItemService items, SavedViewService views, ITransfers transfers, IContactReader contacts, IBizHost host) : PaymentPageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<OpenItemDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What is open, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!items.MayRead)
        {
            return Forbidden();
        }

        var definition = items.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = await ContactNames.OfferAsync(definition, state, contacts, May(ContactNames.Read), items.ListDefinition, ct);
        var result = await items.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, PaymentsModule.OpenItemPages, await ListExport.HrefAsync(transfers, OpenItemList.Id, state.Request, ct));
        var summary = await items.SummaryAsync(null, ct);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, summary) };
        Sub = SubOf(summary);
        return Page();
    }

    private static List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, OpenItemSummaryDto summary)
    {
        var request = state.Request;
        var only = state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == 1 ? request.Filters.GetValueOrDefault(OpenItemList.StatusFilter) : null;
        ViewTab Fixed(string status, int? count, bool alert = false) => new(
            Text.T("payments.OpenItems.Status." + status),
            $"{PaymentsModule.OpenItemPages}?{OpenItemList.StatusFilter}={status}&{ListAddress.View}={ListAddress.NoView}",
            only == status,
            Count: count,
            Alert: alert);
        return
        [
            tabs[0] with { Label = Text.T("payments.OpenItems.Status.open"), Count = summary.Open },
            Fixed(OpenItemList.Overdue, summary.Overdue, alert: true),
            Fixed(OpenItemList.Credit, summary.Credits),
            Fixed(OpenItemList.Settled, null),
            .. tabs.Skip(1),
        ];
    }

    private static string SubOf(OpenItemSummaryDto summary)
    {
        string Sums(Func<OpenItemSumDto, decimal> amount) =>
            string.Join(" + ", summary.Sums.Where(s => amount(s) != 0m).Select(s => PaymentView.Money(amount(s), s.Currency)));
        if (summary.Sums.All(s => s.Receivable == 0m))
        {
            return Text.T("payments.OpenItems.Sub.None");
        }

        var open = Text.T("payments.OpenItems.Sub.Open", Sums(s => s.Receivable));
        return summary.Overdue == 0 ? open : open + " \u00b7 " + Text.T("payments.OpenItems.Sub.Overdue", Sums(s => s.Overdue));
    }
}
