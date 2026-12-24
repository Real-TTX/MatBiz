using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Reports;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Reports;
using MatBiz.Reports.Business;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Reports.Pages.Views;

/// <summary>What a stored view shows (<c>/reports/Views/Run?id=</c>): its chart, its table with the total, and the same rows as a CSV file (<c>?handler=Csv</c>).</summary>
[RequireRight(ReportsModule.Read)]
public sealed class RunModel(ReportViewService views, IBizHost host) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The view.</summary>
    public ViewDto View { get; private set; } = null!;

    /// <summary>What it shows; null when it cannot be worked out any more (<see cref="Error"/> says why).</summary>
    public ReportResultDto? Result { get; private set; }

    /// <summary>Why there is nothing to show.</summary>
    public string? Error { get; private set; }

    /// <summary>Whether the person may export.</summary>
    public bool MayExport => host.Actor.Has(ReportsModule.Export);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await FindAsync(ct) is not { } view)
        {
            return NotFound();
        }

        View = view;
        try
        {
            Result = await views.RunAsync(view.Definition, ct);
        }
        catch (BizException ex)
        {
            Error = Text.T(ex.TextKey, [.. ex.Args]);
        }

        return Page();
    }

    /// <summary>The rows as a CSV file.</summary>
    public async Task<IActionResult> OnGetCsvAsync(CancellationToken ct)
    {
        if (!MayExport)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            var (name, content) = await views.CsvAsync(Id, ct);
            var file = new FileContent(new MemoryStream(content), name, "text/csv; charset=utf-8");
            FileDownload.Prepare(Response, file);
            return File(file.Content, file.ContentType);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException)
        {
            // the page says what is wrong with the view
            return Redirect(ReportAddress.Run(Id));
        }
    }

    private Task<ViewDto?> FindAsync(CancellationToken ct) => host.Actor.CompanyId is null ? Task.FromResult<ViewDto?>(null) : views.GetAsync(Id, ct);
}
