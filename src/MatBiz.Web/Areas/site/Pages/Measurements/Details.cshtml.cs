using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages.Measurements;

/// <summary>A sheet of measurements (<c>/site/Measurements/Details?id=</c>) with its lines; the button finishes it.</summary>
[RequireRight(SiteModule.Read)]
public sealed class DetailsModel(MeasurementService sheets, SiteService sites, AuditTrail audit, IBizHost host) : SitePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    public MeasurementDto Sheet { get; private set; } = null!;

    /// <summary>The currency of the prices of extra work.</summary>
    public string Currency { get; private set; } = string.Empty;

    /// <summary>Whether the site still takes something: closed, or with its final invoice, also as a draft, it refuses every change.</summary>
    public bool IsOpen { get; private set; }

    public PageResult<AuditEntryDto> History { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await sheets.FindAsync(Id, ct) is not { } sheet || await sites.FindAsync(sheet.SiteId, ct) is not { } site)
        {
            return NotFound();
        }

        (Sheet, Currency, IsOpen) = (sheet, site.Currency, SiteRules.IsOpen(site.Status) && site.HasFinalInvoice != true);
        History = await audit.HistoryAsync(new RecordRef(SiteNames.MeasurementRecord, Id), ct: ct);
        return Page();
    }

    /// <summary>Finishes the sheet: from now on it counts.</summary>
    public Task<IActionResult> OnPostFinalizeAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var sheet = await sheets.FinalizeAsync(Id, Revision, ct);
            Flash(Text.T("site.Flash.Finalized", sheet.Title));
            return Redirect(SiteView.Details(sheet.SiteId, SiteView.MeasurementsTab));
        },
        BackTo(SiteView.Sheet(Id)));
}
