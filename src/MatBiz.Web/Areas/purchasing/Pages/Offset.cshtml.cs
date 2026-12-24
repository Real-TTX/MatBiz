using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>Puts what a supplier owes against one of its open invoices (<c>/purchasing/Offset?id=</c> the credit): the invoice and how much. No money moves.</summary>
[RequireRight(PurchasingRights.InvoicesPay)]
public sealed class OffsetModel(PayablesService payables, ICompanyClock clock, IBizHost host) : SupplierMoneyPage(payables, clock, host)
{
    /// <summary>The invoice.</summary>
    [BindProperty]
    public Guid? Invoice { get; set; }

    [BindProperty]
    public string? Amount { get; set; }

    /// <summary>The cash discount that goes back with a part of an invoice paid with one: the credit is worth less by it.</summary>
    public decimal Less => Balance.CashDiscountUntil is null ? Math.Abs(Balance.CashDiscount) : 0m;

    /// <summary>The open invoices of the supplier.</summary>
    public IReadOnlyList<Choice> Targets { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(() => ShowAsync(ct), () => Task.FromResult<IActionResult>(Page()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (!await LoadBalanceAsync(Id, ct))
            {
                return NotFound();
            }

            var amount = ReadNumber(Amount, nameof(Amount));
            if (Invoice is null)
            {
                AddError(nameof(Invoice), Text.T("purchasing.Error.ChooseInvoice"));
            }

            if (amount is null && ModelState.IsValid)
            {
                AddError(nameof(Amount), Text.T("purchasing.Error.InvalidAmount"));
            }

            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            await Payables.OffsetAsync(Id, new SupplierOffsetInput(Invoice!.Value, amount, Date, Key), ct);
            Flash(Text.T("purchasing.Offset.Done"));
            return Redirect(BackHref);
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (!Has(PurchasingRights.InvoicesRead))
        {
            return Forbidden();
        }

        if (!await LoadBalanceAsync(Id, ct))
        {
            return NotFound();
        }

        if (Balance.Open >= 0m)
        {
            AddError(null, Text.T("purchasing.Error.NoCredit"));
            return Leave(BackHref);
        }

        var open = await Payables.OffsetTargetsAsync(Id, ct);
        Targets = [.. open.Select(i => new Choice(i.InvoiceId.ToString("D"), (i.ExternalNumber ?? i.Number) + " \u00b7 " + PurchasingView.Money(i.Open, i.Currency)))];
        Invoice ??= open.FirstOrDefault()?.InvoiceId;
        Amount ??= open.FirstOrDefault(i => i.InvoiceId == Invoice) is { } first ? DocumentFormat.Amount(Math.Min(first.Open, -Balance.Open - Less), Language) : null;
        return Page();
    }
}
