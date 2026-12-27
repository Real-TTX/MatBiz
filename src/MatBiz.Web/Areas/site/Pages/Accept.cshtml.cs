using MatBiz.Contracts;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages;

/// <summary>Asks for the day the customer accepted the work (<c>/site/Accept?id=</c>): the last day of supply of the final invoice.</summary>
[RequireRight(SiteModule.Write)]
public sealed class AcceptModel(SiteService sites, IBizHost host) : SitePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public DateOnly? Day { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    public SiteDto Site { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await sites.FindAsync(Id, ct) is not { } site)
            {
                return NotFound();
            }

            (Site, Revision, Day) = (site, site.Revision, site.AcceptanceDate ?? await sites.TodayAsync(ct));
            return site.NextStatuses.Contains(SiteStatus.Accepted) && site.Status == SiteStatus.Running ? Page() : Redirect(SiteView.Details(Id));
        },
        BackTo(SiteView.Details(Id)));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            Flash(Text.T("site.Flash.Accepted", (await sites.SetStatusAsync(Id, SiteStatus.Accepted, Day, Revision, ct)).Number));
            return Redirect(SiteView.Details(Id));
        },
        ex =>
        {
            AddError(ex.Field == nameof(SiteStatusInput.Date) ? nameof(Day) : null, Said(ex));
            return ShowAsync(ct);
        });

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await sites.FindAsync(Id, ct) is not { } site)
        {
            return NotFound();
        }

        Site = site;
        return Page();
    }
}
