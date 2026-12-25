using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages.Datev;

/// <summary>The export for the tax adviser (<c>/tax/Datev?period=2026-11</c>): what it would hold, what is missing for it, and the exports there are.</summary>
[RequireRight(TaxModule.Export)]
public sealed class IndexModel(DatevExportService exports, VatReturnService returns, IBizHost host) : TaxPageModel(host)
{
    private readonly string _timeZone = host.Actor.TimeZone;

    /// <summary>What to export; empty for everything.</summary>
    [BindProperty(SupportsGet = true)]
    public List<DatevSource> Sources { get; set; } = [];

    /// <summary>Takes what an earlier export has once more.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Again { get; set; }

    [BindProperty(SupportsGet = true, Name = "p")]
    public int PageNumber { get; set; } = 1;

    /// <summary>The period.</summary>
    public TaxPeriod Period { get; private set; } = null!;

    /// <summary>What the one who looks may export.</summary>
    public IReadOnlyList<DatevSource> Allowed { get; private set; } = [];

    /// <summary>What an export would hold; null when one may read nothing of it.</summary>
    public DatevPreviewDto? Preview { get; private set; }

    /// <summary>The exports there are.</summary>
    public PageResult<DatevExportDto> Exports { get; private set; } = null!;

    /// <summary>The pages of the exports.</summary>
    public PagerModel Pager { get; private set; } = null!;

    /// <summary>Whether <paramref name="source"/> is chosen.</summary>
    public bool Takes(DatevSource source) => Sources.Count == 0 || Sources.Contains(source);

    /// <summary>When an export was made, at the time of the one who looks.</summary>
    public string Moment(DateTime utc) => HomeClock.Local(utc, _timeZone).ToString("g", HomeClock.CultureOf(Language));

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct));

    /// <summary>Makes the export.</summary>
    public Task<IActionResult> OnPostExportAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var period = PeriodOr(await returns.LastPeriodAsync(ct));
            await exports.CreateAsync(new DatevRange(period.First, period.Last, Chosen, Again), ct);
            Flash(Text.T("tax.Flash.DatevExported"));
            return Redirect(TaxView.Of(TaxView.DatevPage, period) + "#datev-exports");
        },
        () => ShowAsync(ct));

    /// <summary>The file of an export.</summary>
    public Task<IActionResult> OnGetFileAsync(Guid id, CancellationToken ct) => RunAsync(async () =>
    {
        var file = await exports.FileAsync(id, ct);
        FileDownload.Prepare(Response, file);
        return new FileStreamResult(file.Content, file.ContentType);
    });

    private List<DatevSource>? Chosen => Sources.Count == 0 ? null : Sources;

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Period = PeriodOr(await returns.LastPeriodAsync(ct));
        Allowed = await exports.SourcesAsync(ct);
        Sources = [.. Sources.Where(Allowed.Contains).Distinct()];
        Preview = Allowed.Count == 0 ? null : await exports.PreviewAsync(new DatevRange(Period.First, Period.Last, Chosen, Again), ct);
        Exports = await exports.ListAsync(new PageQuery(PageNumber, 10), ct);
        Pager = new PagerModel { Page = Exports.Page, PageSize = Exports.PageSize, Total = Exports.Matching, Url = p => TaxView.Of(TaxView.DatevPage, Period) + "&p=" + p + "#datev-exports" };
        return Page();
    }
}
