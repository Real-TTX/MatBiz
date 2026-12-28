using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Site.Pages;

/// <summary>How far a line of an order is that nobody measures (<c>/site/Progress?id=</c> the site, <c>&amp;line=</c> the line); an empty field takes the state back.</summary>
[RequireRight(SiteModule.Measure)]
public sealed class ProgressModel(SiteService sites, MeasurementService sheets, IBizHost host) : SitePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid Line { get; set; }

    [BindProperty]
    public string? Percent { get; set; }

    [BindProperty]
    public DateOnly? Day { get; set; }

    public SiteDto Site { get; private set; } = null!;

    public SiteProgressLineDto Item { get; private set; } = null!;

    /// <summary>The next line nobody measures; null after the last one.</summary>
    public Guid? Next { get; private set; }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var shown = await ShowAsync(true, ct);

            // a state that is there keeps its day while nobody changes it: today stands there only for a new one
            Day = shown is PageResult && Item.Day is null ? await sites.TodayAsync(ct) : null;
            return shown;
        },
        BackTo(SiteView.Details(Id, SiteView.MeasurementsTab)));

    public Task<IActionResult> OnPostAsync(bool next, CancellationToken ct) => TryAsync(
        async () =>
        {
            var percent = Number(Percent, nameof(Percent));
            if (!ModelState.IsValid)
            {
                return await ShowAsync(false, ct);
            }

            await sheets.SetLineProgressAsync(Id, Line, percent, Day, ct);
            if (await LoadAsync(ct) is { } missing)
            {
                return missing;
            }

            Flash(percent is { } set ? Text.T("site.Flash.Progress", Item.Name, SiteView.Percent(set)) : Text.T("site.Flash.ProgressGone", Item.Name));
            return Redirect(next && Next is { } following ? SiteView.Progress(Id, following) : SiteView.Details(Id, SiteView.MeasurementsTab));
        },
        ex =>
        {
            AddError(ex.Field, Said(ex));
            return ShowAsync(false, ct);
        });

    private async Task<IActionResult> ShowAsync(bool fresh, CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } missing)
        {
            return missing;
        }

        Percent = fresh ? SiteView.NumberField(Item.Percent) : Percent;
        return Site.Status == SiteStatus.Closed ? Redirect(SiteView.Details(Id, SiteView.MeasurementsTab)) : Page();
    }

    /// <summary>The site and the line; what to answer when one of both is not there.</summary>
    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        if (await sites.FindAsync(Id, ct) is not { } site)
        {
            return NotFound();
        }

        var lines = (await sites.ProgressAsync(Id, ct)).Orders.SelectMany(o => o.Lines).Where(l => l.Done is null || l.Percent is not null || l.OrderLineId == Line).ToList();
        var at = lines.FindIndex(l => l.OrderLineId == Line);
        if (at < 0)
        {
            return NotFound();
        }

        (Site, Item, Next) = (site, lines[at], at + 1 < lines.Count ? lines[at + 1].OrderLineId : null);
        return null;
    }
}
