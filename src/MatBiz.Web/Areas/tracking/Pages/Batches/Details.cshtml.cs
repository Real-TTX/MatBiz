using MatBiz.Contracts;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking.Pages.Batches;

/// <summary>A batch (<c>/tracking/Batches/Details?id=</c>): what is there of it, where it came from and to whom it went, for a recall also as a file.</summary>
[RequireRight(TrackingRights.Read)]
public sealed class DetailsModel(BatchService batches, TraceService traces, IRecordLinks links, IBizHost host) : TrackingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    public BatchDto Batch { get; private set; } = null!;

    public TraceDto Trace { get; private set; } = null!;

    public IRecordLinks Links => links;

    /// <summary>Whether the file of recipients is offered: somebody is in it and who asks may see all of it.</summary>
    public bool MayExport { get; private set; }

    /// <summary>The item; null for whoever may not read items.</summary>
    public string? ItemHref => links.HrefOf(new RecordRef(TrackingModule.ItemType, Batch.ItemId));

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct), () => ShowAsync(ct));

    /// <summary>Everybody the batch went to, as a CSV file.</summary>
    public Task<IActionResult> OnGetRecipientsAsync(CancellationToken ct) => RunAsync(
        async () => await traces.RecipientsCsvAsync(Id, ct) is { } file ? File(file.Content, "text/csv; charset=utf-8", file.Name) : NotFound(),
        () => ShowAsync(ct));

    /// <summary>Releases the batch.</summary>
    public Task<IActionResult> OnPostUnblockAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            try
            {
                await batches.UnblockAsync(Id, Revision, ct);
                Flash(Text.T("tracking.Flash.Unblocked"));
            }
            catch (BizConflictException)
            {
                FlashError(Text.T("tracking.Error.Conflict"));
            }

            return Redirect(TrackingView.Batch(Id));
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await batches.GetAsync(Id, ct) is not { } batch || await traces.TraceBatchAsync(Id, ct) is not { } trace)
        {
            return NotFound();
        }

        (Batch, Trace, MayExport) = (batch, trace, await traces.MayExportAsync(Id, ct));
        return Page();
    }
}
