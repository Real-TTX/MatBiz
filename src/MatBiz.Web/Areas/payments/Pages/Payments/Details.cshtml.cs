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

    /// <summary>Whether what is left is exactly the fee and the interest of a dunning letter of the contact: then that is the first thing to do.</summary>
    public bool IsFee { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await payments.GetAsync(Id, ct) is not { } payment)
        {
            return NotFound();
        }

        Payment = payment;
        IsFee = HasRest && await payments.ProposeFeeAsync(Id, ct) is not null;
        return Page();
    }
}
