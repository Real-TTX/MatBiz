using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Areas.Payments;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages.Invoices;

/// <summary>
/// The invoices and credit notes of suppliers (<c>/purchasing/Invoices</c>): the newest first, with the fixed views "Zu prüfen", "Offen", "Überfällig" and
/// "Bezahlt" before the saved ones.
/// </summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class IndexModel(IncomingInvoiceService invoices, SavedViewService views, ITransfers transfers, IContactReader contacts, IBizHost host) : PurchasingPage(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<PurchaseInvoiceListItem> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What is to be paid, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    /// <summary>There is no invoice at all: the empty list offers the upload itself.</summary>
    public bool IsEmpty => List.Result.Total == 0;

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = invoices.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = await ContactNames.OfferAsync(definition, state, contacts, Has(ContactNames.Read), invoices.ListDefinition, ct);
        var result = await invoices.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, SupplierInvoiceTypes.InvoicePages, await ListExport.HrefAsync(transfers, SupplierInvoiceList.Id, state.Request, ct));
        var summary = await invoices.SummaryAsync(ct);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, summary) };
        Sub = SumsOf(summary);
    }

    /// <summary>What is open to the suppliers, per currency (<c>Offen 1.200,00 €, davon überfällig 80,00 €</c>).</summary>
    internal static string SumsOf(PurchaseInvoiceSummaryDto summary)
    {
        string Sums(Func<PayableSumDto, decimal> amount) =>
            string.Join(" + ", summary.Sums.Where(s => amount(s) != 0m).Select(s => PurchasingView.Money(amount(s), s.Currency)));
        if (summary.Sums.All(s => s.Open == 0m))
        {
            return Text.T("purchasing.Payables.Sub.None");
        }

        var open = Text.T("purchasing.Payables.Sub.Open", Sums(s => s.Open));
        return summary.Overdue == 0 ? open : open + " \u00b7 " + Text.T("purchasing.Payables.Sub.Overdue", Sums(s => s.Overdue));
    }

    private static List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, PurchaseInvoiceSummaryDto summary)
    {
        var request = state.Request;
        var only = state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == 1 ? request.Filters.GetValueOrDefault(SupplierInvoiceList.StatusFilter) : null;
        ViewTab Fixed(string status, int? count, bool alert = false) => new(
            Text.T("purchasing.Invoices.Status." + status),
            $"{SupplierInvoiceTypes.InvoicePages}?{SupplierInvoiceList.StatusFilter}={status}&{ListAddress.View}={ListAddress.NoView}",
            only == status,
            Count: count,
            Alert: alert);
        return
        [
            tabs[0],
            Fixed(SupplierInvoiceList.Draft, summary.Drafts),
            Fixed(SupplierInvoiceList.Open, summary.Open),
            Fixed(SupplierInvoiceList.Overdue, summary.Overdue, alert: true),
            Fixed(SupplierInvoiceList.Paid, null),
            .. tabs.Skip(1),
        ];
    }
}
