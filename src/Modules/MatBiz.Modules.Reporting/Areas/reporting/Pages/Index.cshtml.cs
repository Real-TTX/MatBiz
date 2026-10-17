using MatBiz.Modules.Reporting.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Reporting.Pages;

/// <summary>The figures of a year: totals with the change to the year before, a chart per month (revenue, order intake or payments), the best customers.</summary>
[RequirePermission(ReportingModule.Permissions.Read)]
public sealed class IndexModel(ReportingService reporting, IPlatformContext platform, IEventReplay replay) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public int? Year { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Show { get; set; }

    public YearReport Report { get; private set; } = null!;

    public bool HasFacts { get; private set; }

    public LinkTabsModel Tabs { get; private set; } = null!;

    public string Currency => reporting.Currency;

    /// <summary>The series of the chart: label and the value of each month.</summary>
    public (string Label, Func<MonthFigures, decimal> Value) Series => Show switch
    {
        "auftraege" => ("Auftragseingang", m => m.OrderIntake),
        "zahlungen" => ("Zahlungseingang", m => m.Payments),
        _ => ("Umsatz", m => m.Revenue),
    };

    public async Task OnGetAsync()
    {
        var year = Year is >= 2000 and <= 2100 ? Year.Value : reporting.Today.Year;
        Report = await reporting.YearAsync(year, HttpContext.RequestAborted);
        HasFacts = await reporting.HasFactsAsync(HttpContext.RequestAborted);
        var show = Show is "auftraege" or "zahlungen" ? Show : "umsatz";
        Tabs = new LinkTabsModel("Diagramm",
        [
            new LinkTab("umsatz", "Umsatz", $"/reporting?year={year}", "receipt"),
            new LinkTab("auftraege", "Auftragseingang", $"/reporting?year={year}&show=auftraege", "file-text"),
            new LinkTab("zahlungen", "Zahlungseingang", $"/reporting?year={year}&show=zahlungen", "download"),
        ], show);
        Head($"Kennzahlen {year}", platform.TenantName, ("Finanzen", null), ("Kennzahlen", null));
    }

    /// <summary>The bar chart of the chosen series as SVG (attributes only, no inline style: the content security policy allows no inline styles).</summary>
    public Microsoft.AspNetCore.Html.IHtmlContent Chart()
    {
        const int height = 180;
        const int bar = 40;
        const int gap = 12;
        var (label, value) = Series;
        var values = Report.Months.Select(value).ToList();
        var max = Math.Max(1m, values.Max(Math.Abs));
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        sb.Append(inv, $"<svg viewBox=\"0 0 {12 * (bar + gap)} {height + 40}\" role=\"img\" aria-label=\"{System.Net.WebUtility.HtmlEncode(label)} je Monat\" id=\"chart\">");
        for (var m = 0; m < 12; m++)
        {
            var v = values[m];
            var h = (int)Math.Round(Math.Abs(v) / max * height);
            var x = m * (bar + gap);
            var month = ReportingService.MonthName(m + 1);
            sb.Append("<g><title>").Append(System.Net.WebUtility.HtmlEncode($"{month}: {Fmt.Money(v, Currency)}")).Append("</title>");
            sb.Append(inv, $"<rect class=\"{(v < 0 ? "mb-bar mb-bar--negative" : "mb-bar")}\" x=\"{x}\" y=\"{height - h}\" width=\"{bar}\" height=\"{(v == 0 ? 0 : Math.Max(h, 1))}\" rx=\"3\"></rect>");
            sb.Append(inv, $"<text class=\"mb-axis\" x=\"{x + bar / 2}\" y=\"{height + 16}\" text-anchor=\"middle\">{System.Net.WebUtility.HtmlEncode(month)}</text>");
            if (v != 0)
            {
                sb.Append(inv, $"<text class=\"mb-value\" x=\"{x + bar / 2}\" y=\"{Math.Max(12, height - h - 4)}\" text-anchor=\"middle\">{Fmt.Number(v / 1000m, 1)}k</text>");
            }

            sb.Append("</g>");
        }

        return new Microsoft.AspNetCore.Html.HtmlString(sb.Append("</svg>").ToString());
    }

    public async Task<IActionResult> OnPostCatalogAsync()
    {
        var count = await replay.ReplayAsync(ReportingModule.ModuleId, ReportingModule.SourceEvents, HttpContext.RequestAborted);
        Flash(count == 0 ? "Es gibt noch keine Rechnungen, Zahlungen oder Aufträge." : $"{Ui.Plural(count, "Ereignis", "Ereignisse")} ausgewertet.");
        return Redirect("/reporting");
    }
}
