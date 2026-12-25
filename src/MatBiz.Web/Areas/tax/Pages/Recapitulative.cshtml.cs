using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>The recapitulative statement of a period (<c>/tax/Recapitulative?period=2026-11</c>): a line per VAT ID, goods apart from services.</summary>
[RequireRight(TaxModule.Read)]
public sealed class RecapitulativeModel(TaxReportService reports, VatReturnService returns, IBizHost host) : TaxPageModel(host)
{
    /// <summary>The period.</summary>
    public TaxPeriod Period { get; private set; } = null!;

    /// <summary>The statement.</summary>
    public RecapitulativeDto Statement { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        Period = PeriodOr(await returns.LastPeriodAsync(ct));
        Statement = await reports.RecapitulativeAsync(Period, ct);
        return Page();
    });

    /// <summary>The statement as a CSV file.</summary>
    public Task<IActionResult> OnGetCsvAsync(CancellationToken ct) =>
        RunAsync(async () => Download(await reports.RecapitulativeCsvAsync(PeriodOr(await returns.LastPeriodAsync(ct)), ct), "text/csv; charset=utf-8"));
}
