using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>Takes a booking at an invoice of a supplier back (<c>/purchasing/ReversePayment?id=</c>): a reason and a day; what it settled is open again.</summary>
[RequireRight(PurchasingRights.InvoicesPay)]
public sealed class ReversePaymentModel(PayablesService payables, ICompanyClock clock, IBizHost host) : SupplierMoneyPage(payables, clock, host)
{
    [BindProperty]
    public string? Reason { get; set; }

    /// <summary>The booking.</summary>
    public SupplierPaymentDto Payment { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(() => ShowAsync(ct), () => Task.FromResult<IActionResult>(Page()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (await Payables.PaymentAsync(Id, ct) is not { } payment || !await LoadBalanceAsync(payment.InvoiceId, ct))
            {
                return NotFound();
            }

            await Payables.ReverseAsync(Id, new ReverseInput(Reason, Date), ct);
            Flash(Text.T("purchasing.Reverse.Done"));
            return Redirect(BackHref);
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (!Has(PurchasingRights.InvoicesRead))
        {
            return Forbidden();
        }

        if (await Payables.PaymentAsync(Id, ct) is not { } payment || !await LoadBalanceAsync(payment.InvoiceId, ct))
        {
            return NotFound();
        }

        if (!payment.CanReverse)
        {
            // taken back in the meantime
            AddError(null, Text.T(payment.ReversedById is null ? "purchasing.Error.IsReversal" : "purchasing.Error.AlreadyReversed"));
            return Leave(BackHref);
        }

        Payment = payment;
        return Page();
    }
}
