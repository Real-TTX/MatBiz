using MatBiz.Contracts;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Texts;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Stock.Pages.Stocktakes;

/// <summary>
/// A stocktake (<c>/stock/Stocktakes/Edit</c>). Without an id: choose the location and start. With one: its items read only (each counted on a page of
/// its own, <see cref="LineModel"/>), then post the differences or throw it away. A posted one is only looked at.
/// </summary>
[RequireRight(StockModule.Read)]
public sealed class EditModel(StocktakeService stocktakes, LocationService locations) : UiPageModel
{
    /// <summary>How many items one page shows.</summary>
    public const int PageSize = 100;

    /// <summary>The items nobody counted yet.</summary>
    public const string ShowOpen = "open";

    /// <summary>The items whose count is not what the books say.</summary>
    public const string ShowDifferent = "different";

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Show { get; set; }

    [BindProperty(SupportsGet = true, Name = "page")]
    public int PageNumber { get; set; } = 1;

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public Guid? LocationId { get; set; }

    /// <summary>The stocktake; null while one is started.</summary>
    public StocktakeDto? Stocktake { get; private set; }

    /// <summary>The locations to choose from for a new one.</summary>
    public IReadOnlyList<Choice> Locations { get; private set; } = [];

    /// <summary>The items <see cref="Show"/> lets through, on this page.</summary>
    public IReadOnlyList<StocktakeLineDto> Lines { get; private set; } = [];

    public PagerModel Pager { get; private set; } = null!;

    /// <summary>Whether the person may count now: the right, and the stocktake is open.</summary>
    public bool CanCount => stocktakes.CanBook && Stocktake is { Status: StocktakeStatus.Open };

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is null && !stocktakes.CanBook)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return await LoadAsync(ct) ? Page() : NotFound();
    }

    public async Task<IActionResult> OnPostStartAsync(CancellationToken ct)
    {
        StocktakeDto? started = null;
        if (await TryAsync(async () => started = await stocktakes.StartAsync(new StocktakeStartInput { LocationId = LocationId }, ct)))
        {
            return Redirect("/stock/Stocktakes/Edit?id=" + started!.Id);
        }

        Id = null;
        return await LoadAsync(ct) ? Page() : NotFound();
    }

    public async Task<IActionResult> OnPostPostAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        if (await TryAsync(async () => await stocktakes.PostAsync(id, Revision, ct)))
        {
            Flash(Text.T("stock.Stocktakes.Posted"));
            return Redirect("/stock/Stocktakes/Edit?id=" + id);
        }

        return await LoadAsync(ct) ? Page() : NotFound();
    }

    public async Task<IActionResult> OnPostDiscardAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        if (await TryAsync(async () => await stocktakes.DiscardAsync(id, Revision, ct)))
        {
            Flash(Text.T("stock.Stocktakes.Discarded"));
            return Redirect("/stock/Stocktakes");
        }

        return await LoadAsync(ct) ? Page() : NotFound();
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            var all = await locations.ListAsync(ct: ct);
            Locations = [.. all.Select(l => new Choice(l.Id.ToString("D"), l.Name))];
            LocationId ??= all.FirstOrDefault(l => l.IsDefault)?.Id;
            return true;
        }

        if (await stocktakes.GetAsync(id, ct) is not { } stocktake)
        {
            return false;
        }

        Stocktake = stocktake;
        var shown = stocktake.Items.Where(l => Show switch
        {
            ShowOpen => l.Counted is null,
            ShowDifferent => l.Difference is not (null or 0m),
            _ => true,
        }).ToList();
        var pages = Math.Max(1, (shown.Count + PageSize - 1) / PageSize);
        var page = Math.Clamp(PageNumber, 1, pages);
        Lines = [.. shown.Skip((page - 1) * PageSize).Take(PageSize)];
        Pager = new PagerModel { Page = page, PageSize = PageSize, Total = shown.Count, Url = p => Href(id, Show) + "&page=" + p };
        return true;
    }

    /// <summary>The address of a stocktake showing <paramref name="show"/>.</summary>
    public static string Href(Guid id, string? show = null) => "/stock/Stocktakes/Edit?id=" + id.ToString("D") + (string.IsNullOrEmpty(show) ? string.Empty : "&show=" + Uri.EscapeDataString(show));

    private async Task<bool> TryAsync(Func<Task> work)
    {
        try
        {
            await work();
            return true;
        }
        catch (BizException ex)
        {
            AddError(ex.Field == nameof(LocationId) ? ex.Field : null, Text.T(ex.TextKey, [.. ex.Args]));
            return false;
        }
    }
}
