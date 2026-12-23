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

/// <summary>Offsets a credit with an open invoice of the same contact (<c>/payments/Payments/Offset?credit=</c>): the invoice and how much.</summary>
[RequireRight(PaymentsModule.Record)]
public sealed class OffsetModel(PaymentService payments, OpenItemService items, IBizHost host) : PaymentPageModel(host)
{
    /// <summary>The item the company owes.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Credit { get; set; }

    /// <summary>The invoice.</summary>
    [BindProperty]
    public Guid? Item { get; set; }

    [BindProperty]
    public string? Amount { get; set; }

    /// <summary>The credit.</summary>
    public OpenItemDto CreditItem { get; private set; } = null!;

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
                var booked = await payments.OffsetAsync(new OffsetInput(Credit, item, amount, Id: Key), ct);
                Flash(Text.T("payments.Flash.Offset"));
                return Redirect(PaymentView.Payment(booked.Id));
            }

            return await ShowAsync(ct);
        },
        () => ShowAsync(ct),
        () => PaymentView.Payment(Key));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (!May(PaymentsModule.Read, OpenItemService.ReadInvoices))
        {
            return Forbidden();
        }

        if ((await items.GetAsync(Credit, ct))?.Item is not { } credit)
        {
            return NotFound();
        }

        if (credit.Open >= 0m)
        {
            return Redirect(PaymentView.Item(credit.DocumentAppId));
        }

        CreditItem = credit;
        NewKey();
        var open = credit.ContactAppId is null ? [] : (await items.PayableAsync(credit.ContactAppId, null, ct)).Where(i => i.Currency == credit.Currency).ToList();
        Items = [.. open.Select(i => new Choice(i.Id.ToString("D"), i.DocumentNumber + " \u00b7 " + PaymentView.Money(i.Open, i.Currency)))];
        Item ??= open.FirstOrDefault()?.Id;
        Amount ??= open.FirstOrDefault(i => i.Id == Item) is { } first ? DocumentFormat.Amount(Math.Min(first.Open, -credit.Open), Language) : null;
        return Page();
    }
}
