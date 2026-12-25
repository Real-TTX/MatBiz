using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Used.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Used.Pages;

/// <summary>The purchase price of a sale whose margin is missing (<c>/used/Gap?id=</c>).</summary>
[RequireRight(UsedRights.Margin)]
public sealed class GapModel(MarginService margins, UsedItemService pieces, IBizHost host) : UsedPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? PurchasePrice { get; set; }

    public MarginGapDto Gap { get; private set; } = null!;

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The margins of the month of the sale.</summary>
    public string BackHref => UsedView.Margins(PeriodKind.Month, Gap.SupplyDate, InvoiceDateKind.SupplyDate);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var price = ReadAmount(PurchasePrice, nameof(PurchasePrice));
        if (await TryAsync(() => margins.CloseGapAsync(Id, new MarginGapInput(price), ct)) is { } refused)
        {
            return refused;
        }

        Flash(Text.T("used.Gap.Saved"));
        return Redirect(BackHref);
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (!Has(UsedRights.Write) || await margins.GapAsync(Id, ct) is not { } gap || !MarginService.CanClose(gap.Reason))
        {
            return false;
        }

        Gap = gap;
        Currency = await pieces.CurrencyAsync(ct);
        return true;
    }
}
