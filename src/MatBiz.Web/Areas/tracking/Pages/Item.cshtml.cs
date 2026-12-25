using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking.Pages;

/// <summary>The tab "Serien &amp; Chargen" of an item (<c>/tracking/Item?id=</c>, K-13): how it is tracked, its newest serial numbers, or its batches with what is in stock first.</summary>
[RequireRight(TrackingRights.Read)]
public sealed class ItemModel(
    TrackingSetupService setups, BatchService batches, SerialService serials, IRecordLinks links, IRecordContributions contributions, IModuleSettings<TrackingModule> settings, IBizHost host) : TrackingPage(host)
{
    /// <summary>The numbers the tab shows.</summary>
    private const int Rows = 10;

    /// <summary>The key of the tab.</summary>
    private const string Tab = "tracking.item";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public TrackingMode Mode { get; set; }

    [BindProperty]
    public bool BestBeforeRequired { get; set; }

    [BindProperty]
    public string? WarnDays { get; set; }

    /// <summary>The head of the item with its tabs; null for whoever may not read items.</summary>
    public RecordHeadModel? Head { get; private set; }

    public TrackingSetupDto Setup { get; private set; } = null!;

    public PageResult<BatchDto> Batches { get; private set; } = new([], 0, 0, 1, Rows);

    public PageResult<SerialDto> Serials { get; private set; } = new([], 0, 0, 1, Rows);

    /// <summary>The days of warning of the company.</summary>
    public int DefaultDays => settings.GetInt(TrackingModule.WarnDaysKey, TrackingModule.WarnDaysDefault);

    /// <summary>Where "Zur\u00fcck" leads: the item.</summary>
    public string Return => links.HrefOf(new RecordRef(TrackingModule.ItemType, Id)) ?? TrackingModule.BatchPage;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        // 0 says "nobody set it yet": whoever was faster is not overwritten
        (Revision, Mode, BestBeforeRequired, WarnDays) = (Setup.Revision ?? 0, Setup.Mode, Setup.BestBeforeRequired, Setup.WarnDays?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        int? days = null;
        if (!string.IsNullOrWhiteSpace(WarnDays))
        {
            if (int.TryParse(WarnDays.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var typed))
            {
                days = typed;
            }
            else
            {
                AddError(nameof(WarnDays), Text.T("tracking.Error.WarnDays", TrackingSetupService.MaxWarnDays));
                return await LoadAsync(ct) ? Page() : NotFound();
            }
        }

        return await RunAsync(
            async () =>
            {
                try
                {
                    await setups.SetAsync(Id, new TrackingSetupInput(Mode, BestBeforeRequired, days), Revision, ct);
                }
                catch (BizConflictException)
                {
                    AddError(null, Text.T("tracking.Error.Conflict"));
                    return await LoadAsync(ct) ? Page() : NotFound();
                }

                Flash(Text.T("tracking.Flash.Saved"));
                return Redirect(TrackingView.Item(Id));
            },
            async () => await LoadAsync(ct) ? Page() : NotFound());
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await setups.GetAsync(Id, ct) is not { } setup)
        {
            return false;
        }

        Setup = setup;
        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(TrackingModule.ItemType, Id), Tab, ct);
        var newest = ListRequest.Default with { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [TrackingLists.ItemFilter] = Id.ToString("D") } };
        if (setup.Mode == TrackingMode.Batch)
        {
            Batches = await batches.ListAsync(newest, ct);
        }
        else if (setup.Mode == TrackingMode.Serial)
        {
            Serials = await serials.ListAsync(newest, ct);
        }

        return true;
    }
}
