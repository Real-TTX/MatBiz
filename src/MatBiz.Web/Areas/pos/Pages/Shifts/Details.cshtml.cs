using MatBiz.Contracts;
using MatBiz.Contracts.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages.Shifts;

/// <summary>The report of a shift (<c>/pos/Shifts/Details?id=</c>): sums per way to pay and per rate, the cash and what was counted; to print and as a CSV file.</summary>
[RequireRight(PosRights.Read)]
public sealed class DetailsModel(ShiftService shifts, IBizHost host) : PosPage(host)
{
    /// <summary>The report.</summary>
    public PosShiftReportDto Report { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct) => RunAsync(
        async () =>
        {
            Report = await shifts.ReportAsync(id, ct);
            return Page();
        },
        () => Task.FromResult<IActionResult>(NotFound()));

    /// <summary>The report as a CSV file.</summary>
    public async Task<IActionResult> OnGetCsvAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var (name, content) = await shifts.CsvAsync(id, ct);
            return File(content, "text/csv", name);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
    }
}
