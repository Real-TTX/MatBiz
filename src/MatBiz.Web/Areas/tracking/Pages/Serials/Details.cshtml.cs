using MatBiz.Contracts.Records;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Tracking;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking.Pages.Serials;

/// <summary>A serial number (<c>/tracking/Serials/Details?id=</c>): where it is, where it came from and to whom it went.</summary>
[RequireRight(TrackingRights.Read)]
public sealed class DetailsModel(SerialService serials, TraceService traces, IRecordLinks links, IBizHost host) : TrackingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public SerialDto Serial { get; private set; } = null!;

    public TraceDto Trace { get; private set; } = null!;

    public IRecordLinks Links => links;

    /// <summary>The item; null for whoever may not read items.</summary>
    public string? ItemHref => links.HrefOf(new RecordRef(TrackingModule.ItemType, Serial.ItemId));

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await serials.GetAsync(Id, ct) is not { } serial || await traces.TraceSerialAsync(Id, ct) is not { } trace)
        {
            return NotFound();
        }

        (Serial, Trace) = (serial, trace);
        return Page();
    }
}
