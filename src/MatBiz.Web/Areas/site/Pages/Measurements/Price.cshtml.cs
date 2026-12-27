using MatBiz.Contracts;
using MatBiz.Contracts.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages.Measurements;

/// <summary>The price of extra work, also on a finished sheet (<c>/site/Measurements/Price?id=</c> the sheet, <c>&amp;line=</c> the line).</summary>
[RequireRight(SiteModule.Write)]
[RequireRight(SiteModule.ReadOrders)]
public sealed class PriceModel(MeasurementService sheets, IBizHost host) : SitePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid Line { get; set; }

    [BindProperty]
    public string? UnitPrice { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    public MeasurementDto Sheet { get; private set; } = null!;

    public MeasurementLineDto Item { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        (UnitPrice, Revision) = (SiteView.PriceField(Item.UnitPrice), Item.Revision);
        return Page();
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var price = Number(UnitPrice, nameof(UnitPrice));
            if (!ModelState.IsValid)
            {
                return await LoadAsync(ct) ? Page() : NotFound();
            }

            await sheets.SetPriceAsync(Id, Line, price, Revision, ct);
            Flash(Text.T("site.Flash.PriceSaved"));
            return Redirect(SiteView.Sheet(Id));
        },
        async ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return await LoadAsync(ct) ? Page() : NotFound();
        });

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await sheets.FindAsync(Id, ct) is not { } sheet || sheet.Lines.FirstOrDefault(l => l.Id == Line && l.OrderLineId is null) is not { } line)
        {
            return false;
        }

        (Sheet, Item) = (sheet, line);
        return true;
    }
}
