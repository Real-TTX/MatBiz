using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Payments;

/// <summary>
/// A booking (<c>/payments/Payments/Details?id=</c>): what it is and what it settled, never changed; what is left of a payment goes to an invoice or back to the
/// contact from here, and "Stornieren" books it back.
/// </summary>
[RequireRight(PaymentsModule.Read)]
public sealed class DetailsModel(PaymentService payments, IBizHost host) : PaymentPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The booking.</summary>
    public PaymentDto Payment { get; private set; } = null!;

    /// <summary>Whether something of it can still be used.</summary>
    public bool HasRest => Payment.Unallocated > 0m && Has(PaymentsModule.Record);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await payments.GetAsync(Id, ct) is not { } payment)
        {
            return NotFound();
        }

        Payment = payment;
        return Page();
    }
}
