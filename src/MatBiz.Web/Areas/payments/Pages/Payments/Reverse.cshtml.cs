using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Payments;

/// <summary>Takes a booking back (<c>/payments/Payments/Reverse?id=</c>): a reason and a day; its invoices are open again.</summary>
[RequireRight(PaymentsModule.Read)]
public sealed class ReverseModel(PaymentService payments, ICompanyClock clock, IBizHost host) : PaymentPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    /// <summary>The booking.</summary>
    public PaymentDto Payment { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => ShowAsync(ct);

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            var reversal = await payments.ReverseAsync(Id, new ReverseInput(Reason, Date), ct);
            Flash(Text.T("payments.Flash.Reversed"));
            return Redirect(PaymentView.Payment(reversal.Id));
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await payments.GetAsync(Id, ct) is not { } payment)
        {
            return NotFound();
        }

        if (!payment.CanReverse && ModelState.IsValid)
        {
            // taken back in the meantime, or no right for it: the booking says which
            return Redirect(PaymentView.Payment(Id));
        }

        Payment = payment;
        Date ??= await clock.TodayAsync(ct);
        return Page();
    }
}
