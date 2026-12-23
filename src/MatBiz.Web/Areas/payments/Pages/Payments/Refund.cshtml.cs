using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Payments;

/// <summary>Books money given back (<c>/payments/Payments/Refund?item=</c> for a credit, <c>?payment=</c> for what is left of a payment).</summary>
[RequireRight(PaymentsModule.Record)]
public sealed class RefundModel(PaymentService payments, OpenItemService items, ILookups lookups, ICompanyClock clock, IBizHost host) : PaymentPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Item { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? Payment { get; set; }

    [BindProperty]
    public string? Amount { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public string? Method { get; set; }

    [BindProperty]
    public string? Reference { get; set; }

    /// <summary>What is given back at most.</summary>
    public string Most { get; private set; } = string.Empty;

    /// <summary>The page the person came from, and its name.</summary>
    public (string Name, string Href) From { get; private set; }

    /// <summary>The methods of payment.</summary>
    public IReadOnlyList<Choice> Methods { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(() => ShowAsync(ct), () => Task.FromResult<IActionResult>(Page()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (ReadAmount(Amount, nameof(Amount)) is not { } amount)
            {
                return await ShowAsync(ct);
            }

            var refund = await payments.RefundAsync(new RefundInput { Id = Key, ItemId = Item, PaymentId = Payment, Amount = amount, Date = Date, Method = Method, Reference = Reference }, ct);
            Flash(Text.T("payments.Flash.Refunded"));
            return Redirect(PaymentView.Payment(refund.Id));
        },
        () => ShowAsync(ct),
        () => PaymentView.Payment(Key));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (!May(PaymentsModule.Read) || (Item is not null && !May(OpenItemService.ReadInvoices)))
        {
            return Forbidden();
        }

        decimal most;
        string currency;
        if (Item is { } itemId)
        {
            if ((await items.GetAsync(itemId, ct))?.Item is not { } item)
            {
                return NotFound();
            }

            (most, currency) = (-item.Open, item.Currency);
            From = (item.DocumentNumber ?? string.Empty, PaymentView.Item(item.DocumentAppId));
            Reference ??= item.DocumentNumber;
        }
        else if (Payment is { } paymentId && await payments.GetAsync(paymentId, ct) is { } payment)
        {
            (most, currency) = (payment.Unallocated, payment.Currency);
            From = (PaymentView.Kind(payment.Kind) + " " + PaymentView.Money(payment.Amount, payment.Currency), PaymentView.Payment(payment.Id));
            Reference ??= payment.Reference;
        }
        else
        {
            return NotFound();
        }

        if (most <= 0m)
        {
            return Redirect(From.Href);
        }

        NewKey();
        Most = PaymentView.Money(most, currency);
        Amount ??= DocumentFormat.Amount(most, Language);
        Date ??= await clock.TodayAsync(ct);
        Methods = [new Choice(string.Empty, Text.T("payments.Method.None")), .. (await lookups.ValuesAsync(PaymentsNames.MethodLookup, ct: ct)).Select(v => new Choice(v.Key, v.Label))];
        return Page();
    }
}
