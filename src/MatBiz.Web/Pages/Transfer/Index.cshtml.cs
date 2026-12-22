using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Transfer;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Transfer;

/// <summary>
/// "Import &amp; Export" (<c>/transfer</c>, K-21): the targets the person may import into (with the template of each), the sources they may export
/// (a click downloads the CSV) and the last imports with their state. Each part shows only with its right; the services check them again.
/// </summary>
public sealed class IndexModel(ITransfers transfers, IBizHost host) : UiPageModel
{
    /// <summary>The page of the imports.</summary>
    [BindProperty(SupportsGet = true, Name = "page")]
    public int PageNumber { get; set; } = 1;

    /// <summary>Whether the person may import.</summary>
    public bool CanImport { get; private set; }

    /// <summary>Whether the person may export.</summary>
    public bool CanExport { get; private set; }

    /// <summary>What the person may import into.</summary>
    public IReadOnlyList<ImportTargetDto> Targets { get; private set; } = [];

    /// <summary>What the person may export.</summary>
    public IReadOnlyList<ExportSourceDto> Sources { get; private set; } = [];

    /// <summary>The last imports.</summary>
    public PageResult<ImportJobDto> Jobs { get; private set; } = new([], 0, 0, 1, 20);

    /// <summary>The pager under the imports.</summary>
    public PagerModel Pager { get; private set; } = null!;

    public async Task OnGetAsync(CancellationToken ct)
    {
        CanImport = host.Actor.CompanyId is not null && host.Actor.Has(KernelRights.TransferImport);
        CanExport = host.Actor.CompanyId is not null && host.Actor.Has(KernelRights.TransferExport);
        Targets = await transfers.TargetsAsync(ct);
        Sources = await transfers.SourcesAsync(ct);
        Jobs = await transfers.JobsAsync(new ListRequest { Page = Math.Max(1, PageNumber) }, ct);
        Pager = new PagerModel { Page = Jobs.Page, PageSize = Jobs.PageSize, Total = Jobs.Matching, Url = p => "/transfer?page=" + p };
    }

    /// <summary>The tone of the pill of a state.</summary>
    public static string Tone(ImportJobStatus status) => status switch
    {
        ImportJobStatus.Uploaded => "plain",
        ImportJobStatus.Checked => "info",
        ImportJobStatus.Running => "busy",
        ImportJobStatus.Completed => "ok",
        _ => "error",
    };

    /// <summary>The address of an import.</summary>
    public static string JobHref(ImportJobDto job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return "/transfer/job?id=" + job.Id.ToString("D");
    }
}
