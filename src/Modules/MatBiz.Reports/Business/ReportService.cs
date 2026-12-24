using System.Linq.Expressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Reports.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Reports.Business;

/// <summary>
/// The figures of the company (W-05): of a period, over time, by customer and item, and the single values they are made of. A figure needs the right to read
/// what it is made of (<see cref="Measure"/>), a customer the right to read contacts. Only amounts in the currency of the company are added up.
/// </summary>
public sealed class ReportService
{
    private readonly ReportScope _scope;
    private readonly FactQueries _facts;
    private readonly FactCollector _collector;

    internal ReportService(ReportScope scope, FactQueries facts, FactCollector collector)
    {
        _scope = scope;
        _facts = facts;
        _collector = collector;
    }

    /// <summary>The figures the one who acts may see (<see cref="ReportMeasures"/>), in their order.</summary>
    public IReadOnlyList<string> Measures() => _scope.Actor.CompanyId is null ? [] : [.. _scope.Measures().Select(m => m.Name)];

    /// <summary>Whether the one who acts may see customers in the reports.</summary>
    public bool SeesContacts => _scope.SeesContacts;

    /// <summary>Whether the one who acts may choose an item for a view.</summary>
    public bool SeesItems => _scope.SeesItems;

    /// <summary>The month the fiscal year of the company starts with, 1 to 12.</summary>
    public int FiscalYearStart => _scope.FiscalStart;

    /// <summary>How many customers and items the best lists have.</summary>
    public int TopCount => _scope.TopCount;

    /// <summary>The days and the name of <paramref name="period"/>.</summary>
    /// <exception cref="BizException"><c>period_invalid</c>.</exception>
    public async Task<ReportPeriodDto> PeriodAsync(PeriodInput? period, CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        var today = await _scope.TodayAsync(ct);
        return _scope.PeriodOf(_scope.SpanOf(period, today), period?.Kind ?? PeriodKind.Month, today);
    }

    /// <summary>Whether there is any value the one who acts may see, whatever the period.</summary>
    public async Task<bool> AnyAsync(CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        var kinds = _scope.Kinds();
        return kinds.Count > 0 && await _scope.Db.Fact.AsNoTracking().AnyAsync(f => kinds.Contains(f.Kind), ct);
    }

    /// <summary>Whether older documents are still being read, so that the figures are not complete yet (<see cref="ReadMark"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<bool> ReadingAsync(CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        return !await _collector.IsReadAsync(ct);
    }

    /// <summary>
    /// The figures of <paramref name="period"/> with the period before and the same one a year earlier: while the period runs both only up to the same day, and what is dated ahead of
    /// today, or takes back a document that is, is in the figure, not in its change. The figures the one who acts may not see are left out.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>period_invalid</c>.</exception>
    public async Task<SummaryDto> SummaryAsync(PeriodInput? period, CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        var today = await _scope.TodayAsync(ct);
        var span = _scope.SpanOf(period, today);
        var previous = ComparedDays.Previous(span, today);
        var lastYear = ComparedDays.LastYear(span, today);
        var currency = (await _scope.CompanyAsync(ct)).Currency;
        var measures = _scope.Measures();
        var kinds = _scope.Kinds();
        var totals = kinds.Count == 0 ? new Dictionary<FactKind, Comparison>() : await _facts.TotalsAsync(kinds, currency, span, today, previous, lastYear, ct);
        return new SummaryDto
        {
            Period = _scope.PeriodOf(span, period?.Kind ?? PeriodKind.Month, today),
            PreviousFrom = previous.Span.From,
            PreviousTo = previous.Span.To,
            LastYearFrom = lastYear.Span.From,
            LastYearTo = lastYear.Span.To,
            Currency = currency,
            Figures =
            [
                .. measures.Select(m =>
                {
                    var sums = totals[m.Kind];
                    var (toDate, before, year) = (sums.ToDate.Of(m), sums.Previous.Of(m), sums.LastYear.Of(m));
                    return new FigureDto(m.Name, Text.In(_scope.Language, m.TitleKey), sums.Now.Of(m), before, year)
                    {
                        IsCount = m.IsCount,
                        PreviousChange = toDate is { } a ? PeriodRules.Change(a, before) : null,
                        LastYearChange = toDate is { } b ? PeriodRules.Change(b, year) : null,
                    };
                }),
            ],
            CancelledInvoices = totals.TryGetValue(FactKind.Revenue, out var revenue) ? revenue.Now.Cancelled : 0,
            LeftOut = kinds.Count == 0 ? 0 : await _facts.LeftOutAsync(kinds, currency, span, null, ct),
            Reading = await ReadingAsync(ct),
        };
    }

    /// <summary>
    /// The figure <paramref name="measure"/> per day, week, month or quarter of <paramref name="period"/>, each with the whole value a year earlier. A point that lies ahead
    /// has no value unless something is dated there already.
    /// </summary>
    /// <param name="measure">The figure (<see cref="ReportMeasures"/>), one that adds up.</param>
    /// <param name="period">The period; null for this month.</param>
    /// <param name="grain">The points; null for what suits the length of the period.</param>
    /// <param name="ct">Cancels.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>measure_unknown</c>, <c>period_invalid</c>, <c>too_many_points</c>.</exception>
    public async Task<SeriesDto> SeriesAsync(string? measure, PeriodInput? period, PeriodGrain? grain = null, CancellationToken ct = default)
    {
        var figure = _scope.Require(measure);
        if (figure.Groups.Count == 0)
        {
            throw new BizException("measure_unknown", "reports.Error.MeasureUnknown") { Field = nameof(ViewDefinition.Measure) };
        }

        var today = await _scope.TodayAsync(ct);
        var span = _scope.SpanOf(period, today);
        var points = grain ?? GrainOf(span);
        if (PeriodRules.CountOf(span, points, _scope.FiscalStart) > PeriodRules.MaxBuckets)
        {
            throw new BizException("too_many_points", "reports.Error.TooManyPoints") { Field = nameof(PeriodInput.From) };
        }

        var currency = (await _scope.CompanyAsync(ct)).Currency;
        var sums = await _facts.SeriesAsync(_facts.Facts(figure.Kind, currency), span, points, today, ComparedDays.Whole(PeriodRules.LastYear(span)), ct);
        return new SeriesDto(
            figure.Name,
            Text.In(_scope.Language, figure.TitleKey),
            points,
            _scope.PeriodOf(span, period?.Kind ?? PeriodKind.Month, today),
            currency,
            ReportText.Series(span, _scope.FiscalStart),
            ReportText.Series(PeriodRules.LastYear(span), _scope.FiscalStart),
            [
                .. sums.Select(p => new SeriesPointDto(
                    p.Bucket.Span.From,
                    p.Bucket.Span.To,
                    ReportText.Point(p.Bucket.Span, span, points, _scope.FiscalStart, _scope.Language),
                    p.ValueOf(figure, today),
                    p.Earlier?.Value(figure),
                    PeriodRules.Runs(p.Bucket.Span, today))),
            ]);
    }

    /// <summary>The customers with the most revenue in <paramref name="period"/>, with the names they have now; needs the right to read contacts.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>period_invalid</c>.</exception>
    public Task<IReadOnlyList<RankingRowDto>> TopContactsAsync(PeriodInput? period, int? take = null, CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        _scope.Demand(ReportScope.ReadContacts);
        return TopAsync(false, period, take, ct);
    }

    /// <summary>The items with the most revenue in <paramref name="period"/>, with their newest names.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>period_invalid</c>.</exception>
    public Task<IReadOnlyList<RankingRowDto>> TopItemsAsync(PeriodInput? period, int? take = null, CancellationToken ct = default) => TopAsync(true, period, take, ct);

    /// <summary>The single values the one who acts may see, the newest first (<see cref="FactList"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<FactDto>> FactsAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(ReportsModule.Read);
        var (rows, spec) = await ListAsync(request, ct);
        return await ListRunner.RunAsync(rows, request, spec, ToDto(_scope.SeesContacts), ct);
    }

    /// <summary>Every single value of the list, without pages (CSV).</summary>
    internal async IAsyncEnumerable<FactDto> AllFactsAsync(ListRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        _scope.Demand(ReportsModule.Read);
        var (rows, spec) = await ListAsync(request, ct);
        await foreach (var row in ListRunner.AllAsync(rows, request, spec, ToDto(_scope.SeesContacts)).WithCancellation(ct))
        {
            yield return row;
        }
    }

    /// <summary>The definition of the list of single values; the filters by days, customer, item and tax case name what <paramref name="filters"/> chose.</summary>
    /// <param name="filters">The filters of the request, by their names; null for none.</param>
    /// <param name="ct">Cancels.</param>
    public async Task<ListDefinitionDto> FactsDefinitionAsync(IReadOnlyDictionary<string, string>? filters = null, CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        var language = _scope.Language;
        var chosen = new Dictionary<string, FilterOptionDto>(StringComparer.Ordinal);
        foreach (var (name, value) in filters ?? new Dictionary<string, string>())
        {
            var label = name switch
            {
                FactList.PeriodFilter => FactList.ReadPeriod(value) is { } span ? ReportText.Days(span, language) : value,
                FactList.ContactFilter when value == FactList.None => Text.In(language, "reports.Without.Contact"),
                FactList.ContactFilter when _scope.SeesContacts => await ContactNameAsync(value, ct),
                FactList.ItemFilter => value == FactList.None ? Text.In(language, "reports.Without.Item") : await ItemNameAsync(value, ct),
                FactList.TaxFilter => await TaxNameAsync(value, ct),
                _ => null,
            };
            if (label is not null)
            {
                chosen[name] = new FilterOptionDto(value, label);
            }
        }

        return FactList.Definition(language, _scope.Kinds(), _scope.SeesContacts, chosen);
    }

    /// <summary>
    /// Reads every document of the modules that are on again and writes what is missing or different; the figures stay the same when nothing was. Needs
    /// <see cref="ReportsModule.Manage"/>. Once begun it is read to its end, also when the caller does not wait for the answer; there is never a second one beside it.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>read_running</c> while the company is being read already.</exception>
    public async Task<RebuildDto> RebuildAsync(CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Manage);
        ct.ThrowIfCancellationRequested();
        return await _collector.ReadAllAsync(CancellationToken.None) ?? throw new BizException("read_running", "reports.Error.ReadRunning");
    }

    /// <summary>
    /// The points of a chart that are drawn: all up to the last one that began by today or has a value already (a document may be dated ahead). One without a value before that has
    /// none to show, but its place. Every chart of the reports goes by this, so none hides what the figure beside it contains.
    /// </summary>
    /// <param name="points">The values of the points in their order; null for one that lies ahead without a document.</param>
    public static IReadOnlyList<decimal?> Drawn(IEnumerable<decimal?> points)
    {
        var all = points.ToList();
        return all[..(all.FindLastIndex(p => p is not null) + 1)];
    }

    /// <summary>The points that suit <paramref name="span"/>: days up to five weeks, weeks up to a quarter and a bit, then months, quarters for more than two years.</summary>
    public static PeriodGrain GrainOf(DateSpan span) => span.Days switch
    {
        <= 35 => PeriodGrain.Day,
        <= 100 => PeriodGrain.Week,
        <= 760 => PeriodGrain.Month,
        _ => PeriodGrain.Quarter,
    };

    /// <summary>The name of a tax case in the language of the one who acts, with its rate (<c>Steuerpflichtig 19 %</c>).</summary>
    public async Task<string> TaxCaseNameAsync(string? taxCase, decimal? percent, CancellationToken ct = default)
    {
        var language = _scope.Language;
        if (string.IsNullOrEmpty(taxCase))
        {
            return Text.In(language, "reports.Without.TaxCase");
        }

        var profile = await _scope.Services.GetRequiredService<ITaxProfiles>().ForCompanyAsync(ct);
        var key = profile.CaseNameKey(taxCase);
        var name = TaxTexts.Has(key) ? TaxTexts.Get(key, language) : taxCase;
        return percent is > 0m ? name + " " + percent.Value.ToString("0.##", Kernel.Home.HomeClock.CultureOf(language)) + "\u00a0%" : name;
    }

    /// <summary>The tax cases of the company, as a filter offers them.</summary>
    public async Task<IReadOnlyList<FilterOptionDto>> TaxCasesAsync(CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        var kinds = _scope.Kinds();
        var keys = await _scope.Db.Fact.AsNoTracking().Where(f => kinds.Contains(f.Kind) && f.TaxCase != null).Select(f => f.TaxCase!).Distinct().ToListAsync(ct);
        var options = new List<FilterOptionDto>();
        foreach (var key in keys)
        {
            options.Add(new FilterOptionDto(key, await TaxCaseNameAsync(key, null, ct)));
        }

        return [.. options.OrderBy(o => o.Label, StringComparer.Create(Kernel.Home.HomeClock.CultureOf(_scope.Language), ignoreCase: true))];
    }

    /// <summary>The name of a customer now, or on its newest document when the contact is gone; null for one nobody knows, and for one who may not read contacts.</summary>
    public async Task<string?> ContactNameAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        return _scope.SeesContacts ? (await _facts.ContactNamesAsync([id], ct)).GetValueOrDefault(id) : null;
    }

    /// <summary>The newest name of an item in the reports, with its number; null for one they do not know.</summary>
    public async Task<string?> ItemNameAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        return _scope.Kinds().Count > 0 && (await _facts.ItemNamesAsync([id], ct)).TryGetValue(id, out var item) ? ItemName(item.Number, item.Name) : null;
    }

    /// <summary>An item as a row names it: number and name.</summary>
    internal static string? ItemName(string? number, string? name) => (number, name) switch
    {
        (null, _) => name,
        (_, null) => number,
        _ => number + " \u00b7 " + name,
    };

    private async Task<string> ContactNameAsync(string value, CancellationToken ct) =>
        (Guid.TryParse(value, out var id) ? await ContactNameAsync(id, ct) : null) ?? Text.In(_scope.Language, "reports.Unknown.Contact");

    private async Task<string> ItemNameAsync(string value, CancellationToken ct) =>
        (Guid.TryParse(value, out var id) ? await ItemNameAsync(id, ct) : null) ?? Text.In(_scope.Language, "reports.Unknown.Item");

    private Task<string> TaxNameAsync(string value, CancellationToken ct)
    {
        var (tax, percent) = FactList.ReadTax(value);
        return TaxCaseNameAsync(tax, percent, ct);
    }

    private async Task<IReadOnlyList<RankingRowDto>> TopAsync(bool items, PeriodInput? period, int? take, CancellationToken ct)
    {
        var revenue = _scope.Require(ReportMeasures.Revenue);
        var today = await _scope.TodayAsync(ct);
        var span = _scope.SpanOf(period, today);
        var facts = _facts.Facts(revenue.Kind, (await _scope.CompanyAsync(ct)).Currency);
        var total = await FactQueries.TotalAsync(facts, ComparedDays.Whole(span), ct);
        var rows = await FactQueries.LargestAsync(facts, items, false, span, today, null, true, Math.Clamp(take ?? _scope.TopCount, 1, ReportsModule.MaxTopCount), ct);

        // who gave back as much as they bought is no best customer
        rows = [.. rows.Where(r => r.Now.Amount > 0m)];
        var ids = rows.Select(r => r.Id!.Value).ToList();
        if (items)
        {
            var known = await _facts.ItemNamesAsync(ids, ct);
            return
            [
                .. rows.Select(r => new RankingRowDto(
                    r.Id!.Value, known[r.Id.Value].Name ?? Text.In(_scope.Language, "reports.Unknown.Item"), known[r.Id.Value].Number, r.Now.Amount, PeriodRules.Share(r.Now.Amount, total.Amount), r.Quantity)),
            ];
        }

        var names = await _facts.ContactNamesAsync(ids, ct);
        return
        [
            .. rows.Select(r => new RankingRowDto(
                r.Id!.Value, names.GetValueOrDefault(r.Id.Value) ?? Text.In(_scope.Language, "reports.Unknown.Contact"), null, r.Now.Amount, PeriodRules.Share(r.Now.Amount, total.Amount), null)),
        ];
    }

    private async Task<(IQueryable<Fact> Rows, ListSpec<Fact> Spec)> ListAsync(ListRequest request, CancellationToken ct)
    {
        var kinds = _scope.Kinds();
        return (_scope.Db.Fact.AsNoTracking().Where(f => kinds.Contains(f.Kind)),
            FactList.Spec(kinds, _scope.SeesContacts, (await _scope.CompanyAsync(ct)).Currency, request.Filters));
    }

    private static Expression<Func<Fact, FactDto>> ToDto(bool names) => f => new FactDto
    {
        Kind = f.Kind,
        Date = f.FactDate,
        DocumentType = f.DocumentType,
        DocumentId = f.DocumentAppId,
        Reference = f.Reference,
        ContactId = names ? f.ContactAppId : null,
        ContactName = names ? f.ContactName : null,
        ItemId = f.ItemAppId,
        ItemNumber = f.ItemNumber,
        ItemName = f.ItemName,
        Quantity = f.Quantity,
        Amount = f.Amount,
        Currency = f.Currency,
        TaxCase = f.TaxCase,
        TaxPercent = f.TaxPercent,
    };
}
