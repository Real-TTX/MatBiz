using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Domain.Transfer;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Texts;
using MatBiz.Reports.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Reports.Business;

/// <summary>
/// The stored views (W-05): a figure by month, quarter, customer, item or tax case, over a period, with a comparison and filters. A view belongs to the person who
/// made it; shared (<see cref="ReportsModule.Manage"/>) everyone sees it who may see its figure. A view shows nobody more than the figure itself does.
/// </summary>
public sealed class ReportViewService
{
    /// <summary>The most rows of a view; what is smaller stands together in the last one.</summary>
    public const int MaxRows = 200;

    /// <summary>The bars of a chart by customer, item or tax case; the others stand together in one more.</summary>
    public const int ChartRows = 10;

    /// <summary>The segments of a ring, the last one with the others.</summary>
    public const int RingRows = 6;

    private const string UniqueName = "IX_View_";

    private readonly ReportScope _scope;
    private readonly FactQueries _facts;
    private readonly ReportService _reports;

    internal ReportViewService(ReportScope scope, FactQueries facts, ReportService reports)
    {
        _scope = scope;
        _facts = facts;
        _reports = reports;
    }

    /// <summary>
    /// The views the one who acts sees: their own, and the shared ones whose figure they may see. One's own view stays in the list when its figure is gone, so it can be
    /// changed or deleted.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<ViewDto>> ListAsync(CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        var person = _scope.Actor.PersonId;
        var rows = await _scope.Db.View.AsNoTracking()
            .Where(v => v.Shared || v.OwnerAccountId == person)
            .OrderBy(v => v.Shared).ThenBy(v => v.Position).ThenBy(v => v.Name).ThenBy(v => v.Id)
            .ToListAsync(ct);
        return [.. rows.Select(ToDto).Where(Shown)];
    }

    /// <summary>The view <paramref name="id"/>; null when there is none the one who acts may see.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<ViewDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        return await FindAsync(id, false, ct) is { } row && ToDto(row) is var dto && Shown(dto) ? dto : null;
    }

    /// <summary>Stores a view: a new one of the person who acts without <paramref name="id"/>, else a change of it.</summary>
    /// <param name="input">The view.</param>
    /// <param name="id">The view to change; null for a new one.</param>
    /// <param name="ct">Cancels.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c> (also for a view that is by customer or for one item, stored so or to be, without the right to read those), <c>no_person</c>, <c>not_found</c>, <c>required</c>,
    /// <c>too_long</c>, <c>name_invalid</c>, <c>name_taken</c>, <c>only_owner</c> and what <see cref="RunAsync(ViewDefinition, CancellationToken)"/> refuses.
    /// </exception>
    /// <exception cref="BizConflictException">Somebody changed it meanwhile.</exception>
    public async Task<ViewDto> SaveAsync(ViewInput input, Guid? id = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(ReportsModule.Read);
        var person = _scope.Actor.PersonId ?? throw new BizException("no_person", "lists.Error.NoPerson");
        var row = id is { } known ? await EditableAsync(known, input.Revision, ct) : new View { OwnerAccountId = person };
        if (id is not null)
        {
            // what one may not read one does not see, so one would change it without knowing; one's own view may get another figure when the old one is out of reach
            var stored = DefinitionOf(row);
            DemandReads(stored);
            if (row.OwnerAccountId != person && Measure.Find(stored.Measure) is not null)
            {
                _scope.Require(stored.Measure);
            }
        }

        if (input.Shared)
        {
            _scope.Demand(ReportsModule.Manage);
        }
        else if (row.OwnerAccountId != person)
        {
            throw new BizException("only_owner", "reports.Error.OnlyOwner") { Field = nameof(ViewInput.Shared) };
        }

        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new BizException("required", "reports.Error.NameRequired") { Field = nameof(ViewInput.Name) };
        }

        if (name.Length > View.NameLength)
        {
            throw new BizException("too_long", "reports.Error.NameTooLong", View.NameLength) { Field = nameof(ViewInput.Name) };
        }

        if (name.Any(char.IsControl))
        {
            throw new BizException("name_invalid", "reports.Error.NameInvalid") { Field = nameof(ViewInput.Name) };
        }

        var definition = Clean(input.Definition);
        DemandReads(definition);
        var plan = await PlanAsync(definition, ct);
        var lower = name.ToLowerInvariant();

        // the shared ones among themselves, one's own among themselves: a name says nothing about a view the other does not see
        var others = _scope.Db.View.AsNoTracking().Where(v => v.Id != row.Id && (input.Shared ? v.Shared : !v.Shared && v.OwnerAccountId == row.OwnerAccountId));
        if (await others.AnyAsync(v => v.Name.ToLower() == lower, ct))
        {
            throw Taken(name);
        }

        row.Name = name;
        row.Shared = input.Shared;
        row.Definition = JsonSerializer.Serialize(plan.Definition, BizJson.Options);
        if (id is null)
        {
            row.Position = input.Position ?? ((await _scope.Db.View.Where(v => v.OwnerAccountId == person).MaxAsync(v => (int?)v.Position, ct)) ?? 0) + 10;
            _scope.Db.Add(row);
        }
        else
        {
            row.Position = input.Position ?? row.Position;
        }

        try
        {
            await _scope.Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique && unique.ConstraintName?.StartsWith(UniqueName, StringComparison.Ordinal) == true)
        {
            throw Taken(name);
        }

        return ToDto(row);
    }

    /// <summary>Deletes a view.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    /// <exception cref="BizConflictException">Somebody changed it meanwhile.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Read);
        var row = await EditableAsync(id, revision, ct);
        _scope.Db.Remove(row);
        await _scope.Db.SaveChangesAsync(ct);
    }

    /// <summary>What the view <paramref name="id"/> shows now.</summary>
    /// <exception cref="BizException"><c>not_found</c> and what <see cref="RunAsync(ViewDefinition, CancellationToken)"/> refuses.</exception>
    public async Task<ReportResultDto> RunAsync(Guid id, CancellationToken ct = default) => await RunAsync((await RequireAsync(id, ct)).Definition, ct);

    /// <summary>
    /// What <paramref name="definition"/> shows now: its rows, their total and the chart. A comparison goes up to the same day while the period runs, so the rows
    /// compared add up to the total compared; what is dated ahead of today is in the values, not in their change.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>measure_unknown</c>, <c>forbidden</c> (its module is off, a right is missing), <c>group_invalid</c>, <c>filter_invalid</c>, <c>compare_invalid</c>, <c>display_invalid</c>,
    /// <c>period_invalid</c>, <c>too_many_points</c>.
    /// </exception>
    public async Task<ReportResultDto> RunAsync(ViewDefinition definition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _scope.Demand(ReportsModule.Read);
        var plan = await PlanAsync(Clean(definition), ct);
        var (rows, toDate) = plan.OverTime ? await PointsAsync(plan, ct) : await GroupsAsync(plan, ct);
        return new ReportResultDto
        {
            Period = _scope.PeriodOf(plan.Span, KindOf(plan), plan.Today),
            Compared = plan.Earlier is { } earlier ? _scope.PeriodOf(earlier, PeriodKind.Custom, plan.Today) : null,
            Currency = plan.Currency,
            IsCount = plan.Measure.IsCount,
            Columns = Columns(plan),
            Rows = rows,
            Total = rows.Count == 0 ? null : TotalOf(plan, rows, toDate),
            Chart = Chart(plan, rows),
            LeftOut = await _facts.LeftOutAsync([plan.Measure.Kind], plan.Currency, plan.Span, plan.Filter, ct),
            Reading = await _reports.ReadingAsync(ct),
        };
    }

    /// <summary>The rows of the view <paramref name="id"/> as a CSV file: its columns, one line per row, no line for the total. Needs <see cref="ReportsModule.Export"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c> and what <see cref="RunAsync(ViewDefinition, CancellationToken)"/> refuses.</exception>
    public async Task<(string Name, byte[] Content)> CsvAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(ReportsModule.Export);
        var view = await RequireAsync(id, ct);
        var result = await RunAsync(view.Definition, ct);
        var name = string.Concat(view.Name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ' ? c : '-')).Trim();
        return (name + ".csv", Csv.Write(
            [.. result.Columns.Select(c => c.Key is "change" or "share" ? Text.In(_scope.Language, "reports.View.Percent", c.Title) : c.Title)],
            result.Rows.Select(r => (IReadOnlyList<string?>)[.. result.Columns.Select(c => Cell(c.Key, r, result.IsCount))])));
    }

    /// <summary>What a view may be made of for the one who acts: the figures with the groups each one has.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Choices() =>
        _scope.Measures().Where(m => m.Groups.Count > 0).ToDictionary(m => m.Name, m => (IReadOnlyList<string>)[.. m.Groups.Where(g => g != ReportGroups.Contact || _scope.SeesContacts)]);

    private static string? Cell(string column, ReportRowDto row, bool count)
    {
        string? Amount(decimal? value) => value?.ToString(count ? "0" : "0.00", CultureInfo.InvariantCulture);
        return column switch
        {
            "name" => row.Name,
            "value" => Amount(row.Value),
            "compared" => Amount(row.Compared),
            "change" => (row.Change * 100m)?.ToString("0.0", CultureInfo.InvariantCulture),
            _ => (row.Share * 100m)?.ToString("0.0", CultureInfo.InvariantCulture),
        };
    }

    private static BizException Taken(string name) => new("name_taken", "reports.Error.NameTaken", name) { Field = nameof(ViewInput.Name) };

    private static ViewDefinition Clean(ViewDefinition? definition)
    {
        var view = definition ?? new ViewDefinition();
        var period = view.Period?.Trim() ?? string.Empty;
        return view with
        {
            Measure = view.Measure?.Trim() ?? string.Empty,
            GroupBy = view.GroupBy?.Trim() ?? string.Empty,
            Period = period,
            From = period == ReportPeriods.Fixed ? view.From : null,
            To = period == ReportPeriods.Fixed ? view.To : null,
            Compare = view.Compare?.Trim() ?? ReportCompares.None,
            Display = view.Display?.Trim() ?? ReportDisplays.Table,
            TaxCase = string.IsNullOrWhiteSpace(view.TaxCase) ? null : view.TaxCase.Trim(),
        };
    }

    private static PeriodKind KindOf(Plan plan) => ReportPeriods.Parse(plan.Definition.Period) switch
    {
        RollingPeriod.ThisMonth or RollingPeriod.LastMonth => PeriodKind.Month,
        RollingPeriod.ThisQuarter or RollingPeriod.LastQuarter => PeriodKind.Quarter,
        RollingPeriod.ThisYear or RollingPeriod.LastYear => PeriodKind.Year,
        _ => PeriodKind.Custom,
    };

    /// <summary>Stops one who may not read what <paramref name="definition"/> is made for: customers, or a certain item.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    private void DemandReads(ViewDefinition definition)
    {
        if (!_scope.SeesContacts && OfContacts(definition))
        {
            throw new BizException(Kernel.Hosting.BizActor.ForbiddenCode, "reports.Error.ContactsForbidden") { Field = nameof(ViewDefinition.GroupBy) };
        }

        if (!_scope.SeesItems && definition.ItemId is not null)
        {
            throw new BizException(Kernel.Hosting.BizActor.ForbiddenCode, "reports.Error.ItemsForbidden") { Field = nameof(ViewDefinition.ItemId) };
        }
    }

    /// <summary>Whether a view tells of customers: by its rows, or by being about one of them.</summary>
    private static bool OfContacts(ViewDefinition definition) => definition.GroupBy == ReportGroups.Contact || definition.ContactId is not null;

    /// <summary>Checks <paramref name="definition"/> and works out what is to be read.</summary>
    private async Task<Plan> PlanAsync(ViewDefinition definition, CancellationToken ct)
    {
        static BizException Invalid(string code, string key, string field) => new(code, key) { Field = field };
        var measure = _scope.Require(definition.Measure);
        if (!measure.Groups.Contains(definition.GroupBy, StringComparer.Ordinal))
        {
            throw Invalid("group_invalid", "reports.Error.Group", nameof(ViewDefinition.GroupBy));
        }

        if (OfContacts(definition) && !_scope.SeesContacts)
        {
            throw Invalid(Kernel.Hosting.BizActor.ForbiddenCode, "reports.Error.ContactsForbidden", nameof(ViewDefinition.GroupBy));
        }

        if ((definition.ItemId is not null && !measure.Groups.Contains(ReportGroups.Item)) || (definition.TaxCase is not null && !measure.Groups.Contains(ReportGroups.TaxCase)))
        {
            throw Invalid("filter_invalid", "reports.Error.Filter", definition.ItemId is not null ? nameof(ViewDefinition.ItemId) : nameof(ViewDefinition.TaxCase));
        }

        if (definition.TaxCase is { } tax && !FactList.IsTaxCase(tax))
        {
            throw Invalid("filter_invalid", "reports.Error.TaxCase", nameof(ViewDefinition.TaxCase));
        }

        var overTime = definition.GroupBy is ReportGroups.Month or ReportGroups.Quarter;
        if (!ReportCompares.All.Contains(definition.Compare) || (overTime && definition.Compare == ReportCompares.Previous))
        {
            throw Invalid("compare_invalid", "reports.Error.Compare", nameof(ViewDefinition.Compare));
        }

        if (!ReportDisplays.All.Contains(definition.Display) || (definition.Display == ReportDisplays.Line && !overTime) || (definition.Display == ReportDisplays.Ring && overTime))
        {
            throw Invalid("display_invalid", "reports.Error.Display", nameof(ViewDefinition.Display));
        }

        var today = await _scope.TodayAsync(ct);
        var span = definition.Period == ReportPeriods.Fixed
            ? ReportScope.Own(definition.From, definition.To)
            : ReportPeriods.Parse(definition.Period) is { } rolling
                ? PeriodRules.Of(rolling, today, _scope.FiscalStart)
                : throw Invalid("period_invalid", "reports.Error.PeriodUnknown", nameof(ViewDefinition.Period));
        var grain = definition.GroupBy == ReportGroups.Quarter ? PeriodGrain.Quarter : PeriodGrain.Month;
        if (overTime && PeriodRules.CountOf(span, grain, _scope.FiscalStart) > PeriodRules.MaxBuckets)
        {
            throw Invalid("too_many_points", "reports.Error.TooManyPoints", nameof(ViewDefinition.From));
        }

        DateSpan? earlier = definition.Compare switch
        {
            ReportCompares.LastYear => PeriodRules.LastYearToDate(span, today),
            ReportCompares.Previous => PeriodRules.PreviousToDate(span, today),
            _ => null,
        };
        return new Plan(
            definition, measure, span, earlier, today, grain, overTime, (await _scope.CompanyAsync(ct)).Currency, new FactFilter(definition.ContactId, definition.ItemId, definition.TaxCase));
    }

    /// <summary>The rows over time, and what they add up to by today: that is what the total compares.</summary>
    private async Task<(IReadOnlyList<ReportRowDto> Rows, decimal ToDate)> PointsAsync(Plan plan, CancellationToken ct)
    {
        var facts = _facts.Facts(plan.Measure.Kind, plan.Currency, plan.Filter);
        var points = await _facts.SeriesAsync(facts, plan.Span, plan.Grain, plan.Earlier is not null, plan.Earlier?.To ?? plan.Span.To, ct);
        if (points.All(p => p.Now.Value(plan.Measure) == 0m && p.Earlier is null or { Amount: 0m, Issued: 0 }))
        {
            return ([], 0m);
        }

        // the point that runs is compared up to today, like the period: what is dated ahead in it is read once more, on its own
        var running = plan.Earlier is null ? null : points.FirstOrDefault(p => PeriodRules.Runs(p.Bucket.Span, plan.Today));
        var soFar = running is null ? 0m : (await FactQueries.TotalAsync(facts, PeriodRules.ToDate(running.Bucket.Span, plan.Today), ct)).Value(plan.Measure);
        decimal ToDate(PointSums point) => ReferenceEquals(point, running) ? soFar : point.Now.Value(plan.Measure);
        var rows = points.Select(p =>
        {
            var compared = p.Earlier?.Value(plan.Measure);
            return new ReportRowDto(
                ReportText.Point(p.Bucket.Span, plan.Span, plan.Grain, _scope.FiscalStart, _scope.Language), p.ValueOf(plan.Measure, plan.Today), compared, PeriodRules.Change(ToDate(p), compared))
            {
                Facts = Facts(plan, p.Bucket.Span),
                Runs = PeriodRules.Runs(p.Bucket.Span, plan.Today),
            };
        });
        return ([.. rows], points.Where(p => !PeriodRules.Runs(plan.Span, plan.Today) || p.Bucket.Span.From <= plan.Today).Sum(ToDate));
    }

    /// <summary>The rows by customer, item or tax case, and what they add up to by today: that is what the total compares.</summary>
    private async Task<(IReadOnlyList<ReportRowDto> Rows, decimal ToDate)> GroupsAsync(Plan plan, CancellationToken ct)
    {
        var facts = _facts.Facts(plan.Measure.Kind, plan.Currency, plan.Filter);
        var byTax = plan.Definition.GroupBy == ReportGroups.TaxCase;
        var groups = byTax
            ? await FactQueries.TaxCasesAsync(facts, plan.Span, plan.Today, plan.Earlier, ct)
            : await FactQueries.LargestAsync(facts, plan.Definition.GroupBy == ReportGroups.Item, plan.Measure.IsCount, plan.Span, plan.Today, plan.Earlier, false, MaxRows, ct);
        var sums = groups.Select(g => (Group: g, Value: g.Now.Value(plan.Measure), ToDate: g.ToDate.Value(plan.Measure), Then: g.Earlier.Value(plan.Measure))).ToList();
        var (total, toDate, before) = (sums.Sum(s => s.Value), sums.Sum(s => s.ToDate), sums.Sum(s => s.Then));
        (decimal Value, decimal ToDate, decimal Then) rest = default;
        if (!byTax && groups.Count == MaxRows)
        {
            var all = (await FactQueries.TotalAsync(facts, plan.Span, ct)).Value(plan.Measure);
            var ahead = PeriodRules.ToDate(plan.Span, plan.Today);
            var soFar = plan.Earlier is null || ahead == plan.Span ? all : (await FactQueries.TotalAsync(facts, ahead, ct)).Value(plan.Measure);
            var then = plan.Earlier is { } earlier ? (await FactQueries.TotalAsync(facts, earlier, ct)).Value(plan.Measure) : 0m;
            rest = (all - total, soFar - toDate, then - before);
            (total, toDate) = (all, soFar);
        }

        var names = await NamesAsync(plan, groups, ct);
        var compare = plan.Earlier is not null;
        ReportRowDto Row(string name, decimal value, decimal soFar, decimal then) => new(
            name, value, compare ? then : null, compare ? PeriodRules.Change(soFar, then) : null, PeriodRules.Share(value, total));
        var rows = sums.Where(s => s.Value != 0m || s.Then != 0m).Select(s => Row(names(s.Group), s.Value, s.ToDate, s.Then) with { Facts = Facts(plan, plan.Span, s.Group) }).ToList();
        if (rest != default)
        {
            rows.Add(Row(Text.In(_scope.Language, "reports.View.Others"), rest.Value, rest.ToDate, rest.Then));
        }

        return (rows, toDate);
    }

    /// <summary>How the rows are called: the newest name of a customer or an item, the tax case in words.</summary>
    private async Task<Func<GroupSums, string>> NamesAsync(Plan plan, IReadOnlyList<GroupSums> groups, CancellationToken ct)
    {
        string T(string key) => Text.In(_scope.Language, key);
        var ids = groups.Where(g => g.Id is not null).Select(g => g.Id!.Value).ToList();
        switch (plan.Definition.GroupBy)
        {
            case ReportGroups.Contact:
                var contacts = await _facts.ContactNamesAsync(ids, ct);
                return g => g.Id is { } id ? contacts.GetValueOrDefault(id) ?? T("reports.Unknown.Contact") : T("reports.Without.Contact");
            case ReportGroups.Item:
                var items = await _facts.ItemNamesAsync(ids, ct);
                return g => g.Id is { } id ? ReportService.ItemName(items[id].Number, items[id].Name) ?? T("reports.Unknown.Item") : T("reports.Without.Item");
            default:
                var cases = new Dictionary<(string?, decimal?), string>();
                foreach (var group in groups)
                {
                    cases[(group.TaxCase, group.TaxPercent)] = await _reports.TaxCaseNameAsync(group.TaxCase, group.TaxPercent, ct);
                }

                return g => cases[(g.TaxCase, g.TaxPercent)];
        }
    }

    private static ReportRowDto TotalOf(Plan plan, IReadOnlyList<ReportRowDto> rows, decimal toDate)
    {
        var value = rows.Sum(r => r.Value ?? 0m);
        decimal? compared = plan.Earlier is null ? null : rows.Sum(r => r.Compared ?? 0m);
        return new ReportRowDto(string.Empty, value, compared, PeriodRules.Change(toDate, compared), plan.OverTime ? null : PeriodRules.Share(value, value)) { Facts = Facts(plan, plan.Span) };
    }

    private IReadOnlyList<ReportColumnDto> Columns(Plan plan)
    {
        string T(string key) => Text.In(_scope.Language, key);
        var columns = new List<ReportColumnDto>
        {
            new("name", T("reports.Group." + plan.Definition.GroupBy), false),
            new("value", T(plan.Measure.TitleKey), true),
        };
        if (plan.Earlier is not null)
        {
            columns.Add(new ReportColumnDto("compared", T("reports.Compare." + plan.Definition.Compare), true));
            columns.Add(new ReportColumnDto("change", T("reports.View.Change"), true));
        }
        else if (!plan.OverTime)
        {
            columns.Add(new ReportColumnDto("share", T("reports.View.Share"), true));
        }

        return columns;
    }

    /// <summary>The filters of the list of single values that lead to the value of a row.</summary>
    private static Dictionary<string, string> Facts(Plan plan, DateSpan span, GroupSums? group = null)
    {
        var filters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [FactList.KindFilter] = plan.Measure.Kind.ToString(),
            [FactList.PeriodFilter] = FactList.PeriodValue(span.From, span.To),
            [FactList.CurrencyFilter] = FactList.Own,
        };
        if (plan.Filter.ContactId is { } contact)
        {
            filters[FactList.ContactFilter] = contact.ToString("D");
        }

        if (plan.Filter.ItemId is { } item)
        {
            filters[FactList.ItemFilter] = item.ToString("D");
        }

        if (plan.Filter.TaxCase is { } tax)
        {
            filters[FactList.TaxFilter] = tax;
        }

        if (group is null)
        {
            return filters;
        }

        switch (plan.Definition.GroupBy)
        {
            case ReportGroups.Contact:
                filters[FactList.ContactFilter] = group.Id?.ToString("D") ?? FactList.None;
                break;
            case ReportGroups.Item:
                filters[FactList.ItemFilter] = group.Id?.ToString("D") ?? FactList.None;
                break;
            default:
                filters[FactList.TaxFilter] = FactList.TaxValue(group.TaxCase, group.TaxPercent);
                break;
        }

        return filters;
    }

    private ChartTile? Chart(Plan plan, IReadOnlyList<ReportRowDto> rows)
    {
        if (rows.Count == 0 || plan.Definition.Display == ReportDisplays.Table)
        {
            return null;
        }

        var ring = plan.Definition.Display == ReportDisplays.Ring;
        if (ring && (rows.Any(r => r.Value < 0m) || rows.Sum(r => r.Value ?? 0m) <= 0m))
        {
            return null;
        }

        var shown = rows.ToList();
        if (!plan.OverTime)
        {
            shown = [.. rows.Where(r => !ring || r.Value > 0m)];
            var most = ring ? RingRows - 1 : ChartRows;
            if (shown.Count > most + 1)
            {
                var others = shown.Skip(most).ToList();
                shown =
                [
                    .. shown.Take(most),
                    new ReportRowDto(Text.In(_scope.Language, "reports.View.Others"), others.Sum(r => r.Value ?? 0m), plan.Earlier is null ? null : others.Sum(r => r.Compared ?? 0m)),
                ];
            }
        }

        var culture = HomeClock.CultureOf(_scope.Language);
        string Format(decimal value) => plan.Measure.IsCount ? value.ToString("N0", culture) : HomeClock.Money(value, plan.Currency, culture);
        var title = Text.In(_scope.Language, plan.Measure.TitleKey);

        var values = ReportService.Drawn(shown.Select(r => r.Value));
        var series = new List<ChartSeries>
        {
            new(plan.Earlier is null || ring ? title : ReportText.Days(plan.Span, _scope.Language), [.. values.Select(v => v ?? 0m)], [.. values.Select(v => v is { } known ? Format(known) : ReportText.Nothing)]),
        };
        if (plan.Earlier is { } earlier && !ring)
        {
            var compared = shown.Select(r => r.Compared ?? 0m).ToList();
            series.Add(new ChartSeries(ReportText.Days(earlier, _scope.Language), compared, [.. compared.Select(Format)], IsComparison: true));
        }

        var running = plan.OverTime ? shown.FindIndex(r => r.Runs) : -1;
        return new ChartTile(ring ? ChartType.Ring : plan.Definition.Display == ReportDisplays.Line ? ChartType.Line : ChartType.Bar, [.. shown.Select(r => r.Name)], series)
        {
            Partial = running < 0 ? null : running,
        };
    }

    private async Task<ViewDto> RequireAsync(Guid id, CancellationToken ct) => await GetAsync(id, ct) ?? throw NotFound();

    private static BizException NotFound() => new("not_found", "reports.Error.NotFound");

    /// <summary>The view for a change: one's own, or a shared one with <see cref="ReportsModule.Manage"/>.</summary>
    private async Task<View> EditableAsync(Guid id, long? revision, CancellationToken ct)
    {
        var row = await FindAsync(id, true, ct) ?? throw NotFound();
        if (row.Shared)
        {
            _scope.Demand(ReportsModule.Manage);
        }

        return revision is { } seen && seen != row.Revision ? throw new BizConflictException(row.Revision) : row;
    }

    /// <summary>The view when it is the person's or shared.</summary>
    private Task<View?> FindAsync(Guid id, bool tracked, CancellationToken ct)
    {
        var person = _scope.Actor.PersonId;
        var views = tracked ? _scope.Db.View : _scope.Db.View.AsNoTracking();
        return views.FirstOrDefaultAsync(v => v.AppId == id && (v.Shared || v.OwnerAccountId == person), ct);
    }

    /// <summary>One's own views, and what one may change; of the others those whose figure and rows one may see.</summary>
    private bool Shown(ViewDto view) => view.Mine || view.MayEdit
        || (Measure.Find(view.Definition.Measure) is { } measure && _scope.Sees(measure)
            && (_scope.SeesContacts || !OfContacts(view.Definition)));

    private static ViewDefinition DefinitionOf(View row)
    {
        try
        {
            return Clean(JsonSerializer.Deserialize<ViewDefinition>(row.Definition, BizJson.Options));
        }
        catch (JsonException)
        {
            // a definition of another version nobody can read: the view stays and says that its figure is gone
            return new ViewDefinition { Measure = string.Empty };
        }
    }

    private ViewDto ToDto(View row)
    {
        var definition = DefinitionOf(row);
        var mine = row.OwnerAccountId == _scope.Actor.PersonId;
        return new ViewDto(row.AppId, row.Name, row.Shared, mine, row.Shared ? _scope.Actor.Has(ReportsModule.Manage) : mine, row.Position, definition, row.Revision)
        {
            Summary = Summary(definition),
        };
    }

    /// <summary>What a view shows in words; empty for one whose names are gone.</summary>
    private string Summary(ViewDefinition definition)
    {
        string T(string key, params object[] args) => Text.In(_scope.Language, key, args);
        if (Measure.Find(definition.Measure) is not { } measure || !ReportGroups.All.Contains(definition.GroupBy) || !ReportPeriods.All.Contains(definition.Period))
        {
            return T("reports.View.Broken");
        }

        var period = definition is { Period: ReportPeriods.Fixed, From: { } from, To: { } to } && from <= to
            ? ReportText.Days(new DateSpan(from, to), _scope.Language)
            : T("reports.Rolling." + definition.Period);
        return T("reports.View.Summary", T(measure.TitleKey), T("reports.Group." + definition.GroupBy), period);
    }

    private sealed record Plan(
        ViewDefinition Definition, Measure Measure, DateSpan Span, DateSpan? Earlier, DateOnly Today, PeriodGrain Grain, bool OverTime, string Currency, FactFilter Filter);
}
