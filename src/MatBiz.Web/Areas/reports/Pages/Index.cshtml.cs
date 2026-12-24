using MatBiz.Contracts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Invoicing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Reports;
using MatBiz.Reports.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Reports.Pages;

/// <summary>
/// The figures of the company (<c>/reports</c>): the period (<c>?period=month&amp;day=2026-12-24</c>) with its four key figures, the revenue over time beside the year before, the best
/// customers and items, and the stored views. Everyone sees what the other modules let them read.
/// </summary>
[RequireRight(ReportsModule.Read)]
public sealed class IndexModel(ReportService reports, ReportViewService views, IModules modules, IBizHost host) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "period")]
    public string? PeriodName { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Day { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    /// <summary>The figures of the period.</summary>
    public SummaryDto Summary { get; private set; } = null!;

    /// <summary>The revenue over time; null for one who may not see it.</summary>
    public SeriesDto? Series { get; private set; }

    /// <summary>The best customers; null for one who may not see them.</summary>
    public IReadOnlyList<RankingRowDto>? Contacts { get; private set; }

    /// <summary>The best items; null for one who may not see them.</summary>
    public IReadOnlyList<RankingRowDto>? Items { get; private set; }

    /// <summary>The stored views.</summary>
    public IReadOnlyList<ViewDto> Views { get; private set; } = [];

    /// <summary>Whether there is anything to show, in whatever period.</summary>
    public bool Any { get; private set; }

    /// <summary>Whether the person may see any figure at all.</summary>
    public bool SeesFigures => Summary.Figures.Count > 0;

    private bool SeesRevenue => Summary.Figures.Any(f => f.Measure == ReportMeasures.Revenue);

    /// <summary>Whether an empty company is offered to write an invoice.</summary>
    public bool MayInvoice => modules.IsOn(ModuleIds.Invoicing, host.Actor.CompanyId) && host.Actor.Has(InvoicingModule.Write);

    /// <summary>The address of the period before the one shown, and of the one after it.</summary>
    public string Previous => Beside(PeriodRules.Previous(new DateSpan(Summary.Period.From, Summary.Period.To)));

    /// <inheritdoc cref="Previous"/>
    public string Next => Beside(PeriodRules.Next(new DateSpan(Summary.Period.From, Summary.Period.To)));

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return Redirect("/");
        }

        PeriodInput input;
        try
        {
            input = ModelState.IsValid ? ReportAddress.Read(PeriodName, Day, From, To) : new PeriodInput();
            Summary = await reports.SummaryAsync(input, ct);
            Any = SeesFigures && await reports.AnyAsync(ct);
            Series = Any && SeesRevenue ? await reports.SeriesAsync(ReportMeasures.Revenue, input, null, ct) : null;
        }
        catch (BizException ex) when (ex.Code is "period_invalid" or "too_many_points")
        {
            // an address somebody changed by hand, turned around or over a hundred years: this month
            return Redirect(ReportsModule.Pages);
        }

        if (!Any)
        {
            return Page();
        }

        if (SeesRevenue)
        {
            Contacts = reports.SeesContacts ? await reports.TopContactsAsync(input, null, ct) : null;
            Items = await reports.TopItemsAsync(input, null, ct);
        }

        Views = await views.ListAsync(ct);
        return Page();
    }

    private string Beside(DateSpan span) => Summary.Period.Kind == PeriodKind.Custom
        ? ReportsModule.Pages + "?period=custom&from=" + Iso(span.From) + "&to=" + Iso(span.To)
        : ReportAddress.Page(Summary.Period.Kind, span.From);

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
