using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Service;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Service.Pages.Assets;

/// <summary>An installation (<c>/service/Assets/Details?id=</c>): its maintenance, its orders, and the button that plans the next one.</summary>
[RequireRight(ServiceModule.Read)]
public sealed class DetailsModel(
    AssetService assets, ServiceOrderService orders, ICustomFields fields, AuditTrail audit, IRecordLinks links, IRecordContributions contributions, IBizHost host) : ServicePageModel(host)
{
    /// <summary>How many orders the page shows.</summary>
    public const int Rows = 20;

    private const string AssetTab = "asset";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public AssetDto Asset { get; private set; } = null!;

    public PageResult<ServiceOrderDto> Orders { get; private set; } = null!;

    public RecordTabsModel Tabs { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplayDto> CustomValues { get; private set; } = [];

    public PageResult<AuditEntryDto> History { get; private set; } = null!;

    /// <summary>The page of the customer; null for whoever may not open it.</summary>
    public string? ContactHref { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await assets.FindAsync(Id, ct) is not { } asset)
        {
            return NotFound();
        }

        Asset = asset;
        var record = new RecordRef(ServiceNames.AssetRecord, Id);
        ContactHref = asset.ContactId is { } contact ? links.HrefOf(new RecordRef(ServiceTabs.ContactType, contact)) : null;
        Orders = await orders.ListAsync(new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [OrderList.AssetFilter] = Id.ToString("D") } }, ct);
        CustomValues = await fields.DisplayAsync(ServiceNames.AssetRecord, asset.CustomFields?.GetRawText(), ct);
        History = await audit.HistoryAsync(record, ct: ct);
        Tabs = await RecordView.TabsAsync(contributions, record, [new RecordTabDto(AssetTab, Text.T("service.Record.Asset"), ServiceModule.AssetIcon, ServiceView.Asset(Id), null)], AssetTab, ct);
        return Page();
    }

    /// <summary>Makes the order of the next maintenance and opens it.</summary>
    public Task<IActionResult> OnPostPlanAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var order = await orders.FindAsync(await assets.PlanMaintenanceAsync(Id, ct), ct);
            Flash(Text.T("service.Flash.Planned", order!.Number));
            return Redirect(ServiceView.Order(order.Id));
        },
        BackTo(ServiceView.Asset(Id)));
}
