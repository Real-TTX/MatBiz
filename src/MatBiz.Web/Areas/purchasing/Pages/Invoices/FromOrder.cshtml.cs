using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages.Invoices;

/// <summary>
/// "Rechnung erfassen" at an order (<c>/purchasing/Invoices/FromOrder?order=</c>, from a goods receipt with <c>&amp;receipt=</c>): the number and the day of the
/// paper and the goods receipts it is for. It becomes a draft with what came and is not billed.
/// </summary>
[RequireRight(PurchasingRights.InvoicesWrite)]
public sealed class FromOrderModel(IncomingInvoiceService invoices, ICompanyClock clock, IBizHost host) : PurchasingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Order { get; set; }

    /// <summary>The goods receipt the person came from; empty for the order.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Receipt { get; set; }

    /// <summary>The id of the invoice this form makes: sent twice, it makes one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public string? ExternalNumber { get; set; }

    [BindProperty]
    public DateOnly? InvoiceDate { get; set; }

    /// <summary>The ticked goods receipts.</summary>
    [BindProperty]
    public List<Guid> Receipts { get; set; } = [];

    /// <summary>What there is to bill.</summary>
    public OrderToBillDto Bill { get; private set; } = null!;

    /// <summary>Where the form leads back: the order, for whoever may open it.</summary>
    public string BackHref => Has(PurchasingRights.Read) ? "/purchasing/Details?id=" + Order.ToString("D") : SupplierInvoiceTypes.InvoicePages;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        Key = Guid.CreateVersion7();
        InvoiceDate = await clock.TodayAsync(ct);
        Receipts = [.. Bill.Receipts.Where(r => Receipt is null || r.ReceiptId == Receipt).Select(r => r.ReceiptId)];
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (InvoiceDate is null)
        {
            AddError(nameof(InvoiceDate), Text.T("purchasing.Error.InvoiceDate"));
        }

        if (Receipts.Count == 0)
        {
            AddError(null, Text.T("purchasing.Error.ChooseReceipt"));
        }

        DocumentDto? made = null;
        if (await TryAsync(async () => made = await invoices.CreateFromOrderAsync(
            Order, new OrderInvoiceInput { Id = Key == Guid.Empty ? null : Key, ExternalNumber = ExternalNumber, InvoiceDate = InvoiceDate, Receipts = Receipts }, ct)))
        {
            Flash(Text.T("purchasing.FromOrder.Done"));
            return Redirect(Has(PurchasingRights.InvoicesRead) ? SupplierInvoiceView.Href(made!.TypeId, made.Id) : BackHref);
        }

        return await LoadAsync(ct) ? Page() : NotFound();
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await invoices.ToBillAsync(Order, ct) is not { } bill)
        {
            return false;
        }

        Bill = bill;
        return true;
    }
}
