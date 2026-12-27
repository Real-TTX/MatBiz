using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>The export for an auditor (<c>/tax/AuditExport</c>): a period to export, the exports there are and where they stand, and the role for the auditor.</summary>
[RequireRight(TaxModule.Audit)]
public sealed class AuditExportModel(AuditExportService exports, ICompanyClock clock, IBizHost host) : TaxPageModel(host)
{
    private readonly string _timeZone = host.Actor.TimeZone;

    [BindProperty]
    public DateOnly? From { get; set; }

    [BindProperty]
    public DateOnly? To { get; set; }

    /// <summary>The id the export gets: a form that is sent twice makes one.</summary>
    [BindProperty]
    public Guid? ExportId { get; set; }

    [BindProperty(SupportsGet = true, Name = "p")]
    public int PageNumber { get; set; } = 1;

    /// <summary>The exports.</summary>
    public PageResult<AuditExportDto> Exports { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    /// <summary>Whether one is being made.</summary>
    public bool IsBusy => Exports.Items.Any(e => e.State is AuditExportState.Waiting or AuditExportState.Running);

    /// <summary>Whether the person may make the role for an auditor, and it is not there yet.</summary>
    public bool CanMakeRole { get; private set; }

    /// <summary>A moment, at the time of the one who looks.</summary>
    public string Moment(DateTime utc) => HomeClock.Local(utc, _timeZone).ToString("g", HomeClock.CultureOf(Language));

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct));

    /// <summary>Asks for the export.</summary>
    public Task<IActionResult> OnPostExportAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            await exports.CreateAsync(new AuditExportInput(From ?? default, To ?? default, ExportId), ct);
            Flash(Text.T("tax.Flash.AuditExport"));
            return Redirect(TaxView.AuditPage + "#audit-exports");
        },
        () => ShowAsync(ct));

    /// <summary>Makes the role for an auditor.</summary>
    public Task<IActionResult> OnPostRoleAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            Flash(Text.T("tax.Flash.AuditRole", (await exports.MakeRoleAsync(ct)).Name));
            return Redirect(TaxView.AuditPage);
        },
        () => ShowAsync(ct));

    /// <summary>The file of an export.</summary>
    public Task<IActionResult> OnGetFileAsync(Guid id, CancellationToken ct) => RunAsync(async () =>
    {
        var file = await exports.FileAsync(id, ct);
        FileDownload.Prepare(Response, file);
        return new FileStreamResult(file.Content, file.ContentType);
    });

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        // an audit asks for years that are over
        var year = (await clock.TodayAsync(ct)).Year - 1;
        From ??= new DateOnly(year, 1, 1);
        To ??= new DateOnly(year, 12, 31);
        ExportId ??= Guid.CreateVersion7();
        Exports = await exports.ListAsync(new PageQuery(PageNumber, 10), ct);
        Pager = new PagerModel { Page = Exports.Page, PageSize = Exports.PageSize, Total = Exports.Matching, Url = p => TaxView.AuditPage + "?p=" + p + "#audit-exports" };
        CanMakeRole = await exports.CanMakeRoleAsync(ct);
        return Page();
    }
}
