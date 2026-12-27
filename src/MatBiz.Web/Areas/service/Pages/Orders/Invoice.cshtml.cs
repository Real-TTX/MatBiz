using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Service;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Service.Pages.Orders;

/// <summary>The tab "Serviceauftrag" of an invoice (<c>/service/Orders/Invoice?id=</c>, K-13). 404 for an invoice that was made of none, or that the one who acts does not see.</summary>
[RequireRight(ServiceModule.Read)]
public sealed class InvoiceModel(ServiceOrderService orders, IRecordLinks links, IRecordContributions contributions, IBizHost host) : ServicePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    public ServiceOrderDto Order { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(InvoicingDocuments.Invoice, Id), ServiceTabs.Invoice, ct) is not { } head || await orders.OfInvoiceAsync(Id, ct) is not { } order)
        {
            return NotFound();
        }

        (Head, Order) = (head, order);
        return Page();
    }
}
