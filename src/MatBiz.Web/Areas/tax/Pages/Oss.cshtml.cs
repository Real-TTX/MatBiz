using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>The one-stop shop of a quarter (<c>/tax/Oss?period=2026-Q4</c>): the distance sales per country and rate, and those of the year against the threshold.</summary>
[RequireRight(TaxModule.Read)]
public sealed class OssModel(TaxReportService reports, VatReturnService returns, IBizHost host) : TaxPageModel(host)
{
    /// <summary>The quarter.</summary>
    public TaxPeriod Period { get; private set; } = null!;

    /// <summary>The sales.</summary>
    public OssDto Oss { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        Period = TaxView.As(PeriodOr(await returns.LastPeriodAsync(ct)), TaxPeriodKind.Quarter);
        Oss = await reports.OssAsync(Period.Year, Period.Number, ct);
        return Page();
    });
}
