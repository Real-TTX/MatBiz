using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Service.Pages.Orders;

/// <summary>A service order (<c>/service/Orders/Details?id=</c>): its hours and material, what is to be done and was done, and the next step.</summary>
[RequireRight(ServiceModule.Read)]
public sealed class DetailsModel(
    ServiceOrderService orders, ServiceBillingService billing, ICustomFields fields, AuditTrail audit, IRecordLinks links, IRecordContributions contributions, IBizHost host) : ServicePageModel(host)
{
    private const string OrderTab = "order";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The revision the person saw when it pressed a button.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    public ServiceOrderDto Order { get; private set; } = null!;

    public RecordTabsModel Tabs { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplayDto> CustomValues { get; private set; } = [];

    public PageResult<AuditEntryDto> History { get; private set; } = null!;

    /// <summary>The page of the customer; null for whoever may not open it.</summary>
    public string? ContactHref { get; private set; }

    /// <summary>The invoice that names this order already although the order does not stand on it: billing it once more is asked for.</summary>
    public ServiceInvoiceRef? OtherInvoice { get; private set; }

    /// <summary>Whether the person said yes to a second invoice.</summary>
    [BindProperty]
    public bool Again { get; set; }

    /// <summary>Whether the one who acts may bill orders.</summary>
    public bool MayBill => billing.MayBill;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await orders.FindAsync(Id, ct) is not { } order)
        {
            return NotFound();
        }

        Order = order;
        OtherInvoice = await billing.OtherInvoiceAsync(order, ct);
        var record = new RecordRef(ServiceNames.OrderRecord, Id);
        ContactHref = order.ContactId is { } contact ? links.HrefOf(new RecordRef(ServiceTabs.ContactType, contact)) : null;
        CustomValues = await fields.DisplayAsync(ServiceNames.OrderRecord, order.CustomFields?.GetRawText(), ct);
        History = await audit.HistoryAsync(record, ct: ct);
        Tabs = await RecordView.TabsAsync(contributions, record, [new RecordTabDto(OrderTab, Text.T("service.Record.Order"), ServiceModule.OrderIcon, ServiceView.Order(Id), null)], OrderTab, ct);
        return Page();
    }

    public Task<IActionResult> OnPostStartAsync(CancellationToken ct) => MoveAsync(ServiceOrderStatus.InProgress, "service.Flash.Started", ct);

    public Task<IActionResult> OnPostReopenAsync(CancellationToken ct) => MoveAsync(ServiceOrderStatus.InProgress, "service.Flash.Reopened", ct);

    public Task<IActionResult> OnPostCancelAsync(CancellationToken ct) => MoveAsync(ServiceOrderStatus.Cancelled, "service.Flash.Cancelled", ct);

    /// <summary>Makes the draft of the invoice and opens it.</summary>
    public Task<IActionResult> OnPostBillAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var result = await billing.BillAsync(Id, Revision, Again, ct);
            Flash(Text.T(result.Existing ? "service.Flash.BilledBefore" : "service.Flash.Billed", result.Order.Number));
            return Redirect(ServiceView.Invoice(result.InvoiceId));
        },
        BackTo(ServiceView.Order(Id)));

    private Task<IActionResult> MoveAsync(ServiceOrderStatus status, string flash, CancellationToken ct) => TryAsync(
        async () =>
        {
            Flash(Text.T(flash, (await orders.SetStatusAsync(Id, status, revision: Revision, ct: ct)).Number));
            return Redirect(ServiceView.Order(Id));
        },
        BackTo(ServiceView.Order(Id)));
}
