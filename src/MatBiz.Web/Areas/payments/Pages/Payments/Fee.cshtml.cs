using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Payments;

/// <summary>
/// Books what is left of a payment as the fee or the interest of a dunning letter (<c>/payments/Payments/Fee?id=</c>). When it is exactly what a letter of the contact asked for, that
/// amount stands there; else the person says how much.
/// </summary>
[RequireRight(PaymentsModule.Record)]
public sealed class FeeModel(PaymentService payments, ICompanyClock clock, IBizHost host) : PaymentPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The letter that asked for it.</summary>
    [BindProperty]
    public Guid? Notice { get; set; }

    [BindProperty]
    public string? Amount { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    /// <summary>The payment.</summary>
    public PaymentDto Payment { get; private set; } = null!;

    /// <summary>What the page says of the rest.</summary>
    public string Sub { get; private set; } = string.Empty;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(() => ShowAsync(true, ct), () => Task.FromResult<IActionResult>(NotFound()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (ReadAmount(Amount, nameof(Amount)) is not { } amount)
            {
                return await ShowAsync(false, ct);
            }

            await payments.BookFeeAsync(Id, new FeeInput(amount, Notice, Date, Key), ct);
            Flash(Text.T("payments.Flash.Fee"));
            return Redirect(PaymentView.Payment(Id));
        },
        () => ShowAsync(false, ct),
        () => PaymentView.Payment(Id));

    private async Task<IActionResult> ShowAsync(bool fill, CancellationToken ct)
    {
        if (!May(PaymentsModule.Read))
        {
            return Forbidden();
        }

        if (await payments.GetAsync(Id, ct) is not { } payment)
        {
            return NotFound();
        }

        if (payment.Unallocated <= 0m)
        {
            return Leave(PaymentView.Payment(Id));
        }

        Payment = payment;
        NewKey();
        Date ??= await clock.TodayAsync(ct);
        var rest = PaymentView.Money(payment.Unallocated, payment.Currency);
        var proposal = await payments.ProposeFeeAsync(Id, ct);
        if (fill && proposal is not null)
        {
            (Amount, Notice) = (DocumentFormat.Amount(proposal.Amount, Language), proposal.NoticeId);
        }

        Sub = proposal is null ? Text.T("payments.Fee.Sub", rest) : Text.T("payments.Fee.Sub.Notice", rest, proposal.NoticeNumber);
        return Page();
    }
}
