using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>
/// The tab "Wareneingang" of an order (<c>/purchasing/OrderReceipts?id=</c>, K-13): what is ordered, received and open of every line, and its goods
/// receipts. "Wareneingang buchen" is there for whoever may while something is open. 404 for an order the one who acts does not see.
/// </summary>
[RequireRight(PurchasingModule.Read)]
public sealed class OrderReceiptsModel(ReceiptService receipts, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PurchasingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    /// <summary>The order with what is open of it.</summary>
    public ExpectedOrderDto Order { get; private set; } = null!;

    /// <summary>The goods receipts, the oldest first.</summary>
    public IReadOnlyList<ReceiptDto> Receipts { get; private set; } = [];

    /// <summary>Whether the one who acts opens goods receipts and books them.</summary>
    public bool CanReceive => receipts.CanReceive;

    /// <summary>Whether something may still be booked.</summary>
    public bool CanBook => CanReceive && Order.State is PurchaseOrderStates.Ordered or PurchaseOrderStates.PartiallyReceived;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(PurchasingDocuments.Order, Id), PurchasingTabs.Receipts, ct) is not { } head
            || await receipts.OpenAsync(Id, ct) is not { } order)
        {
            return NotFound();
        }

        (Head, Order) = (head, order);
        Receipts = await receipts.ListAsync(Id, ct);
        return Page();
    }

    /// <summary>The page of a goods receipt; null for whoever may not open it.</summary>
    public string? HrefOf(ReceiptDto receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return CanReceive ? "/purchasing/Receipts/" + (receipt.Phase == DocumentPhase.Draft ? "Edit" : "Details") + "?id=" + receipt.Id.ToString("D") : null;
    }
}
