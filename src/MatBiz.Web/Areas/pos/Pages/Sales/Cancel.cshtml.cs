using MatBiz.Contracts.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages.Sales;

/// <summary>Takes a whole sale back (<c>/pos/Sales/Cancel?id=</c>): a counter receipt, the money and the goods go back. Sent twice it makes one.</summary>
[RequireRight(PosRights.Cancel)]
public sealed class CancelModel(SaleService sales, IBizHost host) : PosPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    /// <summary>The sale.</summary>
    public PosSaleDto Sale { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => ShowAsync(ct);

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var cancellation = await sales.CancelAsync(Id, new PosCancelInput(Reason), ct);
            Flash(Text.T("pos.Flash.Cancelled", cancellation.Number));
            return Redirect(PosView.Sale(cancellation.Id));
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await sales.FindAsync(Id, ct) is not { } sale)
        {
            return NotFound();
        }

        Sale = sale;
        return sale.CanCancel ? Page() : Redirect(PosView.Sale(Id));
    }
}
