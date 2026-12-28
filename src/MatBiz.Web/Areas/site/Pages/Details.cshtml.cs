using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Areas.Site.Pages;

/// <summary>A construction site (<c>/site/Details?id=</c>): how far it is, its orders, its measurements, its invoices and its files, each on a tab.</summary>
[RequireRight(SiteModule.Read)]
public sealed class DetailsModel(
    SiteService sites,
    MeasurementService sheets,
    SiteBillingService billing,
    ICustomFields fields,
    AuditTrail audit,
    IRecordLinks links,
    IRecordContributions contributions,
    IAttachments attachments,
    KernelFileOptions options,
    IBizHost host) : SitePageModel(host)
{
    /// <summary>The first tab.</summary>
    public const string OverviewTab = "overview";

    /// <summary>How many sheets the tab shows.</summary>
    public const int Rows = 50;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    /// <summary>The revision the person saw when it pressed a button.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    public SiteDto Site { get; private set; } = null!;

    public RecordTabsModel Tabs { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplayDto> CustomValues { get; private set; } = [];

    public PageResult<AuditEntryDto> History { get; private set; } = null!;

    /// <summary>The page of the customer; null for whoever may not open it.</summary>
    public string? ContactHref { get; private set; }

    /// <summary>The sheets, on their tab.</summary>
    public PageResult<MeasurementDto>? Sheets { get; private set; }

    /// <summary>How far the lines are, on the tab of the sheets.</summary>
    public SiteProgressDto? Progress { get; private set; }

    /// <summary>The invoices, on their tab.</summary>
    public IReadOnlyList<SiteInvoiceDto> Invoices { get; private set; } = [];

    /// <summary>The files, on their tab.</summary>
    public AttachmentsView? Files { get; private set; }

    /// <summary>Whether the one who acts may bill sites.</summary>
    public bool MayBill => billing.MayBill;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await sites.FindAsync(Id, ct) is not { } site)
        {
            return NotFound();
        }

        Site = site;
        var record = new RecordRef(SiteNames.SiteRecord, Id);
        RecordTabDto Own(string key, string icon, int? count = null) => new(key, Text.T("site.Tab." + key), icon, SiteView.Details(Id, key == OverviewTab ? null : key), count);
        List<RecordTabDto> tabs = [Own(OverviewTab, "info"), Own(SiteView.OrdersTab, "clipboard", site.OrderCount == 0 ? null : site.OrderCount), Own(SiteView.MeasurementsTab, SiteModule.SheetIcon)];
        if (Has(SiteModule.ReadInvoices))
        {
            tabs.Add(Own(SiteView.InvoicesTab, "currency"));
        }

        tabs.Add(Own(SiteView.FilesTab, "paperclip"));
        Tab = tabs.Exists(t => t.Key == Tab) ? Tab : OverviewTab;
        Tabs = await RecordView.TabsAsync(contributions, record, tabs, Tab!, ct);
        switch (Tab)
        {
            case SiteView.MeasurementsTab:
                Sheets = await sheets.ListAsync(new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [MeasurementList.SiteFilter] = Id.ToString("D") } }, ct);
                Progress = await sites.ProgressAsync(Id, ct);
                break;
            case SiteView.InvoicesTab:
                Invoices = await billing.InvoicesAsync(Id, ct);
                break;
            case SiteView.FilesTab:
                Files = await AttachmentsView.LoadAsync(attachments, options, record, SiteView.Details(Id, SiteView.FilesTab), ct);
                break;
            case OverviewTab:
                ContactHref = site.ContactId is { } contact ? links.HrefOf(new RecordRef(ContactModel.ContactType, contact)) : null;
                CustomValues = await fields.DisplayAsync(SiteNames.SiteRecord, site.CustomFields?.GetRawText(), ct);
                History = await audit.HistoryAsync(record, ct: ct);
                break;
        }

        return Page();
    }

    /// <summary>Moves the site to another state; the acceptance has a page of its own.</summary>
    public Task<IActionResult> OnPostStatusAsync(SiteStatus status, CancellationToken ct) => TryAsync(
        async () =>
        {
            Flash(Text.T("site.Flash.Status", (await sites.SetStatusAsync(Id, status, revision: Revision, ct: ct)).Number, SiteView.Status(status).Label));
            return Redirect(SiteView.Details(Id));
        },
        BackTo(SiteView.Details(Id)));

    /// <summary>Brings the statement of the draft that waits up to date, and opens it.</summary>
    public Task<IActionResult> OnPostRefreshAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var draft = await billing.RefreshAsync(Id, ct);
            Flash(Text.T("site.Flash.Refreshed"));
            return Redirect(SiteView.Invoice(draft.DocumentId));
        },
        BackTo(SiteView.Details(Id, SiteView.InvoicesTab)));

    /// <summary>Takes an order off.</summary>
    public Task<IActionResult> OnPostRemoveOrderAsync(Guid order, CancellationToken ct) =>
        DoAsync(() => sites.RemoveOrderAsync(Id, order, Revision, ct), Text.T("site.Flash.OrderRemoved"), SiteView.Details(Id, SiteView.OrdersTab));
}
