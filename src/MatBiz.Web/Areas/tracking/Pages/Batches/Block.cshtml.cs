using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking.Pages.Batches;

/// <summary>Blocks a batch (<c>/tracking/Batches/Block?id=</c>): the reason says why.</summary>
[RequireRight(TrackingRights.Block)]
public sealed class BlockModel(BatchService batches, IBizHost host) : TrackingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    public BatchDto Batch { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct), () => ShowAsync(ct));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            await batches.BlockAsync(Id, Reason, ct: ct);
            Flash(Text.T("tracking.Flash.Blocked"));
            return Redirect(TrackingView.Batch(Id));
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await batches.GetAsync(Id, ct) is not { } batch)
        {
            return NotFound();
        }

        Batch = batch;
        return Page();
    }
}
