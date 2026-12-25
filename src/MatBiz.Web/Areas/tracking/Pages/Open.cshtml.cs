using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking.Pages;

/// <summary>"Offene Zuordnungen" (<c>/tracking/Open</c>): the movements of the stock nobody named numbers for, the oldest first, each with a page of its own.</summary>
[RequireRight(TrackingRights.Read)]
public sealed class OpenModel(AssignmentService assignments, BatchService batches, IRecordLinks links, IBizHost host) : TrackingPage(host)
{
    public PageResult<OpenAssignmentDto> Items { get; private set; } = null!;

    public TrackingTabs Tabs { get; private set; } = null!;

    public IRecordLinks Links => links;

    public async Task<IActionResult> OnGetAsync([FromQuery(Name = "page")] int? number, CancellationToken ct)
    {
        Items = await assignments.OpenAsync(page: number ?? 1, ct: ct);
        var summary = await batches.SummaryAsync(ct);
        Tabs = new TrackingTabs("Open", Items.Total, summary.Expired + summary.Expiring);
        return Page();
    }
}
