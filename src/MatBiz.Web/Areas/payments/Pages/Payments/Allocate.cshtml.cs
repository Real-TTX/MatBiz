using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Payments;

/// <summary>What is left of a payment goes to one invoice of its contact (<c>/payments/Payments/Allocate?id=</c>): the invoice and how much, one at a time.</summary>
[RequireRight(PaymentsModule.Record)]
public sealed class AllocateModel(PaymentService payments, OpenItemService items, IBizHost host) : PaymentPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The invoice.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Item { get; set; }

    [BindProperty]
    public string? Amount { get; set; }

    /// <summary>The payment.</summary>
    public PaymentDto Payment { get; private set; } = null!;

    /// <summary>The invoices to choose from.</summary>
    public IReadOnlyList<Choice> Items { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(() => ShowAsync(ct), () => Task.FromResult<IActionResult>(Page()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (Item is not { } item)
            {
                AddError(nameof(Item), Text.T("payments.Error.ChooseItem"));
            }
            else if (ReadAmount(Amount, nameof(Amount)) is { } amount)
            {
                var booked = await payments.AllocateAsync(Id, new AllocateInput([new AllocationInput(item, amount)], Id: Key), ct);
                Flash(Text.T("payments.Flash.Allocated"));
                return Redirect(PaymentView.Payment(booked.OriginId ?? booked.Id));
            }

            return await ShowAsync(ct);
        },
        () => ShowAsync(ct),
        () => PaymentView.Payment(Id));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (!May(PaymentsModule.Read, OpenItemService.ReadInvoices))
        {
            return Forbidden();
        }

        if (await payments.GetAsync(Id, ct) is not { } payment)
        {
            return NotFound();
        }

        if (payment.Unallocated <= 0m)
        {
            return Redirect(PaymentView.Payment(Id));
        }

        Payment = payment;
        NewKey();
        var open = (await items.PayableAsync(payment.ContactAppId, null, ct)).Where(i => i.Currency == payment.Currency).ToList();
        Items = [.. open.Select(i => new Choice(i.Id.ToString("D"), i.DocumentNumber + " \u00b7 " + PaymentView.Money(i.Open, i.Currency)))];
        Item ??= open.FirstOrDefault()?.Id;
        Amount ??= open.FirstOrDefault(i => i.Id == Item) is { } first ? DocumentFormat.Amount(Math.Min(first.Open, payment.Unallocated), Language) : null;
        return Page();
    }
}
