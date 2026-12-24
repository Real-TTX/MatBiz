using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>
/// Books a payment to a supplier, or money that came back of a credit (<c>/purchasing/Pay?id=</c>). What is open stands there, less the cash discount that can
/// still be taken; a smaller amount without cash discount leaves the rest open. It moves no money: that does the bank.
/// </summary>
[RequireRight(PurchasingRights.InvoicesPay)]
public sealed class PayModel(PayablesService payables, ILookups lookups, ICompanyClock clock, IBizHost host) : SupplierMoneyPage(payables, clock, host)
{
    [BindProperty]
    public string? Amount { get; set; }

    [BindProperty]
    public string? CashDiscount { get; set; }

    [BindProperty]
    public string? Method { get; set; }

    [BindProperty]
    public string? Reference { get; set; }

    /// <summary>The ways to pay.</summary>
    public IReadOnlyList<Choice> Methods { get; private set; } = [];

    /// <summary>The supplier owes the company: money came in.</summary>
    public bool IsRefund => Balance.Open < 0m;

    /// <summary>Whether the paper knows a cash discount at all.</summary>
    public bool OffersDiscount => Balance.CashDiscountPercent > 0m;

    /// <summary>The last day of the cash discount, while it is not over; null else.</summary>
    public DateOnly? DiscountUntil { get; private set; }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (await ShowAsync(ct) is { } answer)
            {
                return answer;
            }

            // a refund of an invoice that was paid with cash discount comes back without it
            var discount = IsRefund ? Math.Abs(Balance.CashDiscount) : DiscountUntil is null ? 0m : Balance.CashDiscount;
            Amount = DocumentFormat.Amount(Math.Abs(Balance.Open) - discount, Language);
            CashDiscount = DocumentFormat.Amount(discount, Language, blankZero: true);
            Method = Methods.Skip(1).FirstOrDefault()?.Value;
            return Page();
        },
        () => Task.FromResult<IActionResult>(Page()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (!await LoadBalanceAsync(Id, ct))
            {
                return NotFound();
            }

            var amount = ReadNumber(Amount, nameof(Amount));
            var discount = ReadNumber(CashDiscount, nameof(CashDiscount));
            if (amount is null && ModelState.IsValid)
            {
                AddError(nameof(Amount), Text.T("purchasing.Error.InvalidAmount"));
            }

            if (Date is null)
            {
                AddError(nameof(Date), Text.T("purchasing.Error.PaymentDate"));
            }

            if (!ModelState.IsValid)
            {
                return await AgainAsync(ct);
            }

            var refund = IsRefund;
            await Payables.PayAsync(
                Id, new SupplierPaymentInput { Id = Key, Date = Date, Amount = amount!.Value, CashDiscount = discount ?? 0m, Method = string.IsNullOrEmpty(Method) ? null : Method, Reference = Reference }, ct);
            Flash(Text.T(refund ? "purchasing.Pay.Done.Refund" : "purchasing.Pay.Done"));
            return Redirect(BackHref);
        },
        () => AgainAsync(ct));

    private async Task<IActionResult> AgainAsync(CancellationToken ct) => await ShowAsync(ct) ?? Page();

    private async Task<IActionResult?> ShowAsync(CancellationToken ct)
    {
        if (!Has(PurchasingRights.InvoicesRead))
        {
            return Forbidden();
        }

        if (!await LoadBalanceAsync(Id, ct))
        {
            return NotFound();
        }

        if (Balance.Open == 0m)
        {
            // somebody was faster, or the page the person came from is old
            AddError(null, Text.T("purchasing.Error.NothingToPay", DocumentNumber));
            return Leave(BackHref);
        }

        DiscountUntil = Balance is { Open: > 0m, CashDiscount: > 0m, CashDiscountUntil: { } until } && until >= await TodayAsync(ct) ? until : null;
        Methods = [new Choice(string.Empty, "\u2013"), .. (await lookups.ValuesAsync(SupplierInvoiceTypes.PaymentMethods, ct: ct)).Select(v => new Choice(v.Key, v.Label))];
        return null;
    }
}
