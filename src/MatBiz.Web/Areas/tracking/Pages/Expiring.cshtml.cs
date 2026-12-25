using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Tracking.Pages;

/// <summary>"L\u00e4uft bald ab" (<c>/tracking/Expiring</c>): the batches in stock whose best before date comes within the days of warning, or is over.</summary>
[RequireRight(TrackingRights.Read)]
public sealed class ExpiringModel(BatchService batches, AssignmentService assignments, IBizHost host) : TrackingPage(host)
{
    public IReadOnlyList<BatchDto> Items { get; private set; } = [];

    public TrackingTabs Tabs { get; private set; } = null!;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Items = await batches.ExpiringAsync(ct: ct);
        Tabs = new TrackingTabs("Expiring", (await assignments.OpenAsync(ct: ct)).Total, Items.Count);
    }
}
