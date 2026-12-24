using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Areas.Payments;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>
/// What the company owes its suppliers (<c>/purchasing/Payables</c>): the oldest due first, with the cash discount that can still be taken; the fixed views
/// "Überfällig", "Bald fällig", "Mit Skonto", "Guthaben" and "Erledigt" stand before the saved ones.
/// </summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class PayablesModel(
    PayablesService payables, IncomingInvoiceService invoices, SavedViewService views, ITransfers transfers, IContactReader contacts, ICompanyClock clock, IBizHost host) : PurchasingPage(host)
{
    private DateOnly _today;

    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<PayableDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What is open, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    /// <summary>Whether the cash discount can still be taken today.</summary>
    public bool HasDiscount(PayableDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item is { Open: > 0m, CashDiscount: > 0m, CashDiscountUntil: { } until } && until >= _today;
    }

    public async Task OnGetAsync(CancellationToken ct)
    {
        _today = await clock.TodayAsync(ct);
        var definition = payables.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = await ContactNames.OfferAsync(definition, state, contacts, Has(ContactNames.Read), payables.ListDefinition, ct);
        var result = await payables.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, PurchasingModule.PayablesPage, await ListExport.HrefAsync(transfers, PayablesList.Id, state.Request, ct));
        var summary = await invoices.SummaryAsync(ct);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, summary) };
        Sub = Invoices.IndexModel.SumsOf(summary);
    }

    private static List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, PurchaseInvoiceSummaryDto summary)
    {
        var request = state.Request;
        var only = state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == 1 ? request.Filters.GetValueOrDefault(PayablesList.StatusFilter) : null;
        ViewTab Fixed(string status, int? count = null, bool alert = false) => new(
            Text.T("purchasing.Payables.Status." + status),
            $"{PurchasingModule.PayablesPage}?{PayablesList.StatusFilter}={status}&{ListAddress.View}={ListAddress.NoView}",
            only == status,
            Count: count,
            Alert: alert);
        return
        [
            tabs[0] with { Label = Text.T("purchasing.Payables.Status.open"), Count = summary.Open },
            Fixed(PayablesList.Overdue, summary.Overdue, alert: true),
            Fixed(PayablesList.Due, summary.Due),
            Fixed(PayablesList.Discount),
            Fixed(PayablesList.Credit),
            Fixed(PayablesList.Settled),
            .. tabs.Skip(1),
        ];
    }
}
