using System.Globalization;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Reports.Business;

/// <summary>
/// The revenue of the period of "Heute" (K-18), with its change to the period before: up to the same day while it runs, and the tile says so. It needs the right to read
/// invoices, like the figure.
/// </summary>
internal sealed class RevenueTile(ReportScope scope, FactQueries facts) : ITile
{
    public string Id => "reports.revenue";

    public string? Permission => ReportsModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 110;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var revenue = Measure.Find(ReportMeasures.Revenue)!;
        if (!scope.Sees(revenue))
        {
            return null;
        }

        var span = new DateSpan(context.From, context.To);
        var before = PeriodRules.PreviousToDate(span, context.Today);
        var sums = (await facts.TotalsAsync([revenue.Kind], context.Currency, span, before, before, ct))[revenue.Kind];
        var (value, basis) = (sums[0].Amount, sums[1].Amount);
        var change = PeriodRules.Change(value, basis);
        var period = context.Period.ToString();
        return new TileDto(Id, TileKind.Kpi, context.Text("reports.Tile.Revenue", Name(context, span)))
        {
            Icon = "bar-chart",
            Href = Href(context),
            Kpi = new KpiTile(
                context.Money(value),
                ReportText.Change(change, context.Culture),
                change switch { null or 0m => TileTone.None, > 0m => TileTone.Ok, _ => TileTone.Error },
                change is null
                    ? null
                    : PeriodRules.Runs(span, context.Today)
                        ? context.Text("reports.Tile.Revenue." + period + ".ToDate", ReportText.ShortDay(before.To, context.TextLanguage))
                        : context.Text("reports.Tile.Revenue." + period))
            {
                RawValue = value,
                RawDelta = change,
            },
        };
    }

    /// <summary>The page with the period of the tile. "Heute" counts calendar quarters and years; with another fiscal year the page gets the days themselves.</summary>
    private string Href(TileContext context)
    {
        var fiscal = context.Period switch
        {
            HomePeriod.Year => scope.FiscalStart != 1,
            HomePeriod.Quarter => scope.FiscalStart % 3 != 1,
            _ => false,
        };
        return ReportsModule.Pages + (fiscal
            ? "?period=custom&from=" + context.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&to=" + context.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "?period=" + HomePeriods.NameOf(context.Period));
    }

    private static string Name(TileContext context, DateSpan span) => context.Period switch
    {
        HomePeriod.Week => context.Text("reports.Point.Week", ISOWeek.GetWeekOfYear(span.From.ToDateTime(TimeOnly.MinValue))),
        HomePeriod.Quarter => context.Text("reports.Tile.Quarter", PeriodRules.QuarterOf(span.From)),
        HomePeriod.Year => span.From.Year.ToString(CultureInfo.InvariantCulture),
        _ => span.From.ToString("MMMM", HomeClock.CultureOf(context.TextLanguage)),
    };
}

/// <summary>
/// The revenue over time on "Heute" (K-18) beside the year before: the months of the running fiscal year, its quarters, or the last twelve weeks. The months a year
/// earlier are whole; the running one is drawn as such.
/// </summary>
internal sealed class RevenueChartTile(ReportScope scope, FactQueries facts) : ITile
{
    /// <summary>The weeks of the chart while "Heute" shows a week.</summary>
    private const int Weeks = 12;

    public string Id => "reports.revenueByMonth";

    public string? Permission => ReportsModule.Read;

    public TileSize Size => TileSize.Wide;

    public int Order => 150;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var revenue = Measure.Find(ReportMeasures.Revenue)!;
        if (!scope.Sees(revenue))
        {
            return null;
        }

        var (span, grain) = context.Period switch
        {
            HomePeriod.Week => (new DateSpan(context.From.AddDays(-7 * (Weeks - 1)), context.To), PeriodGrain.Week),
            HomePeriod.Quarter => (PeriodRules.Of(PeriodKind.Year, context.Today, scope.FiscalStart), PeriodGrain.Quarter),
            _ => (PeriodRules.Of(PeriodKind.Year, context.Today, scope.FiscalStart), PeriodGrain.Month),
        };
        var lastYear = PeriodRules.LastYear(span);
        var points = await facts.SeriesAsync(facts.Facts(revenue.Kind, context.Currency), span, grain, true, lastYear.To, ct);
        var values = points.Where(p => p.Bucket.Span.From <= context.Today).Select(p => p.Now.Amount).ToList();
        var earlier = points.Select(p => p.Earlier?.Amount ?? 0m).ToList();
        if (values.All(v => v == 0m) && earlier.All(v => v == 0m))
        {
            // nothing to draw yet; the key figure says 0
            return null;
        }

        var running = points.ToList().FindIndex(p => PeriodRules.Runs(p.Bucket.Span, context.Today));
        return new TileDto(Id, TileKind.Chart, context.Text("reports.Tile.Chart"))
        {
            Icon = "bar-chart",
            Href = grain == PeriodGrain.Week ? ReportsModule.Pages : ReportsModule.Pages + "?period=year",
            MoreText = context.Text("reports.Module.Name"),
            Size = TileSize.Wide,
            Chart = new ChartTile(
                ChartType.Bar,
                [.. points.Select(p => ReportText.Point(p.Bucket.Span, span, grain, scope.FiscalStart, context.TextLanguage))],
                [
                    new ChartSeries(ReportText.Series(span, scope.FiscalStart), values, [.. values.Select(context.Money)]),
                    new ChartSeries(ReportText.Series(lastYear, scope.FiscalStart), earlier, [.. earlier.Select(context.Money)], IsComparison: true),
                ])
            {
                Partial = running < 0 ? null : running,
            },
        };
    }
}

/// <summary>The single values as a CSV file (K-21): what the list shows with its search, filters and sort, without customers for one who may not read contacts.</summary>
internal sealed class FactExport(ReportService reports, IBizHost host) : IExportSource
{
    public string Type => FactList.Id;

    public string LabelKey => "reports.Facts.Title";

    public string Permission => ReportsModule.Export;

    public string? ListId => FactList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
    [
        "reports.Column.Date", "reports.Column.Kind", "reports.Column.Document", .. reports.SeesContacts ? ["reports.Column.Contact"] : Array.Empty<string>(),
        "reports.Column.ItemNumber", "reports.Column.Item", "reports.Column.Quantity", "reports.Column.TaxCase", "reports.Column.TaxPercent", "reports.Column.Amount", "reports.Column.Currency",
    ]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var language = BizLanguages.Normalize(host.Actor.Language);
        var cases = new Dictionary<string, string>(StringComparer.Ordinal);
        await foreach (var fact in reports.AllFactsAsync(query ?? ListRequest.Default, ct))
        {
            if (fact.TaxCase is { } key && !cases.ContainsKey(key))
            {
                cases[key] = await reports.TaxCaseNameAsync(key, null, ct);
            }

            yield return
            [
                fact.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Text.In(language, "reports.Kind." + fact.Kind),
                fact.Reference,
                .. reports.SeesContacts ? [fact.ContactName] : Array.Empty<string?>(),
                fact.ItemNumber,
                fact.ItemName,
                fact.Quantity.ToString("0.###", CultureInfo.InvariantCulture),
                fact.TaxCase is { } tax ? cases[tax] : null,
                fact.TaxPercent?.ToString("0.##", CultureInfo.InvariantCulture),
                fact.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                fact.Currency,
            ];
        }
    }
}
