using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Texts;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>The reorder level and the target level of one item (<c>/stock/Reorder?id=</c>).</summary>
[RequireRight(StockModule.Manage)]
public sealed class ReorderModel(StockService stock, LocationService locations) : StockFormPage(stock, locations)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? ReorderLevel { get; set; }

    [BindProperty]
    public string? TargetLevel { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadItemAsync(ct))
        {
            return NotFound();
        }

        (Revision, ReorderLevel, TargetLevel) = (Level!.Revision, StockView.Field(Level.ReorderLevel), StockView.Field(Level.TargetLevel));
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var level = Number(ReorderLevel, nameof(ReorderLevel));
        var target = Number(TargetLevel, nameof(TargetLevel));
        if (await TryAsync(async () => await Stock.SetReorderLevelAsync(Id, new ReorderInput { ReorderLevel = level, TargetLevel = target, Revision = Revision }, ct)))
        {
            Flash(Text.T("stock.Reorder.Saved"));
            return Redirect(StockView.ItemHref(Id));
        }

        return await LoadItemAsync(ct) ? Page() : NotFound();
    }

    private async Task<bool> LoadItemAsync(CancellationToken ct)
    {
        ItemId = Id;
        await LoadAsync(ct);
        return Level is not null;
    }
}
