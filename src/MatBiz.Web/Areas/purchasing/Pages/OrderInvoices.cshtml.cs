using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>
/// The tab "Rechnungen" of an order (<c>/purchasing/OrderInvoices?id=</c>, W-04): how much of each line is ordered, received and billed, and the invoices and
/// credit notes of the supplier for it. 404 for an order the one who acts does not see.
/// </summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class OrderInvoicesModel(IncomingInvoiceService invoices, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PurchasingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    /// <summary>The lines of the order.</summary>
    public IReadOnlyList<OrderLineBilledDto> Lines { get; private set; } = [];

    /// <summary>The invoices and credit notes, the newest first.</summary>
    public IReadOnlyList<PurchaseInvoiceListItem> Invoices { get; private set; } = [];

    /// <summary>Whether something came that no invoice has yet, and the one who acts may write one.</summary>
    public bool CanBill { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(PurchasingDocuments.Order, Id), PurchasingTabs.OrderInvoices, ct) is not { } head
            || await invoices.BilledAsync(Id, ct) is not { } lines)
        {
            return NotFound();
        }

        (Head, Lines) = (head, lines);
        Invoices = await invoices.OfOrderAsync(Id, ct);
        CanBill = Has(PurchasingRights.InvoicesWrite) && await invoices.ToBillAsync(Id, ct) is { Receipts.Count: > 0 };
        return Page();
    }
}
