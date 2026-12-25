using MatBiz.Contracts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Used;
using MatBiz.Used.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Used.Pages;

/// <summary>
/// The margins of a month, a quarter or a year (<c>/used/Margins</c>): the sums per rate, the sales whose purchase price is missing, and every entry with its document.
/// The day of the VAT return counts, so both show the same figures; or the day of supply, or the date of the document.
/// </summary>
[RequireRight(UsedRights.Margin)]
public sealed class MarginsModel(MarginService margins, ITransfers transfers, ICompanyClock clock, IBizHost host) : UsedPage(host)
{
    /// <summary>The kind of period (<c>month</c>, <c>quarter</c>, <c>year</c>).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Period { get; set; }

    /// <summary>A day of the period; without one today.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public InvoiceDateKind By { get; set; } = InvoiceDateKind.TaxDay;

    public PeriodKind Kind { get; private set; }

    /// <summary>What a person calls the period (<c>Dezember 2026</c>).</summary>
    public string Name { get; private set; } = string.Empty;

    public MarginTotals Totals { get; private set; } = null!;

    public PageResult<MarginRecordDto> Entries { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public string Previous { get; private set; } = string.Empty;

    public string Next { get; private set; } = string.Empty;

    /// <summary>The CSV of the period.</summary>
    public string? Export { get; private set; }

    /// <summary>Whether the person may add a missing purchase price.</summary>
    public bool CanClose => Has(UsedRights.Write);

    /// <summary>Whether the documents can be opened.</summary>
    public bool OpensDocuments => Has("invoicing.read");

    public async Task OnGetAsync([FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        Kind = UsedView.Periods.FirstOrDefault(k => string.Equals(k.ToString(), Period, StringComparison.OrdinalIgnoreCase), PeriodKind.Month);
        var day = From ?? await clock.TodayAsync(ct);
        var span = PeriodRules.Of(Kind, day < PeriodRules.Min ? PeriodRules.Min : day > PeriodRules.Max ? PeriodRules.Max : day);
        var culture = DocumentFormat.Culture(Language);
        Name = Kind switch
        {
            PeriodKind.Year => span.From.Year.ToString(culture),
            PeriodKind.Quarter => Text.T("used.Period.Quarter", PeriodRules.QuarterOf(span.From), span.From.Year),
            _ => span.From.ToString("MMMM yyyy", culture),
        };
        (Previous, Next) = (UsedView.Margins(Kind, PeriodRules.Previous(span).From, By), UsedView.Margins(Kind, PeriodRules.Next(span).From, By));

        var query = new MarginQuery(span.From, span.To, By, Math.Max(1, page ?? 1));
        Totals = await margins.TotalsAsync(query, ct);
        Entries = await margins.ListAsync(query, ct);
        Pager = new PagerModel { Page = Entries.Page, PageSize = Entries.PageSize, Total = Entries.Matching, Url = number => UsedView.Margins(Kind, span.From, By) + "&page=" + number };
        Export = Entries.Total == 0 ? null : await ListExport.HrefAsync(transfers, MarginList.Id, MarginList.Request(query), ct);
    }
}
