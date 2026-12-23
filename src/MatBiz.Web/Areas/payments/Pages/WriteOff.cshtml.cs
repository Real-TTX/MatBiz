using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages;

/// <summary>Writes off what is left of an item (<c>/payments/WriteOff?item=</c>), with a reason and a right of its own.</summary>
[RequireRight(PaymentsModule.Manage)]
public sealed class WriteOffModel(PaymentService payments, OpenItemService items, ICompanyClock clock, IBizHost host) : PaymentPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Item { get; set; }

    [BindProperty]
    public string? Amount { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    /// <summary>The item.</summary>
    public OpenItemDto OpenItem { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(() => ShowAsync(ct), () => Task.FromResult<IActionResult>(Page()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (ReadAmount(Amount, nameof(Amount)) is not { } amount)
            {
                return await ShowAsync(ct);
            }

            await payments.WriteOffAsync(Item, new WriteOffInput(amount, Reason, Date, Key), ct);
            Flash(Text.T("payments.Flash.WrittenOff"));
            return Redirect(PaymentView.Item((await items.GetAsync(Item, ct))!.Item.DocumentAppId));
        },
        () => ShowAsync(ct),
        () => PaymentView.Payment(Key));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (!items.MayRead)
        {
            return Forbidden();
        }

        if ((await items.GetAsync(Item, ct))?.Item is not { } item)
        {
            return NotFound();
        }

        if (item.Open == 0m)
        {
            return Redirect(PaymentView.Item(item.DocumentAppId));
        }

        OpenItem = item;
        NewKey();
        Amount ??= DocumentFormat.Amount(Math.Abs(item.Open), Language);
        Date ??= await clock.TodayAsync(ct);
        return Page();
    }
}
