using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Reports.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Reports.Business;

/// <summary>Only the values of a customer, an item, a tax case; null for all.</summary>
internal sealed record FactFilter(Guid? ContactId = null, Guid? ItemId = null, string? TaxCase = null);

/// <summary>The days of a comparison.</summary>
/// <param name="Span">The days.</param>
/// <param name="Until">
/// The day by which a value must be comparable (<see cref="Fact.ComparedFrom"/>): the last one of <paramref name="Span"/> when that is only the first part of a period, so what takes back
/// a document of its rest waits for that document. A whole period is compared as it is, with everything dated in it.
/// </param>
internal readonly record struct ComparedDays(DateSpan Span, DateOnly Until)
{
    /// <summary>All of <paramref name="span"/>.</summary>
    public static ComparedDays Whole(DateSpan span) => new(span, DateOnly.MaxValue);

    /// <inheritdoc cref="PeriodRules.ToDate"/>
    public static ComparedDays ToDate(DateSpan span, DateOnly today) => Of(span, PeriodRules.ToDate(span, today));

    /// <inheritdoc cref="PeriodRules.PreviousToDate"/>
    public static ComparedDays Previous(DateSpan span, DateOnly today) => Of(PeriodRules.Previous(span), PeriodRules.PreviousToDate(span, today));

    /// <inheritdoc cref="PeriodRules.LastYearToDate"/>
    public static ComparedDays LastYear(DateSpan span, DateOnly today) => Of(PeriodRules.LastYear(span), PeriodRules.LastYearToDate(span, today));

    private static ComparedDays Of(DateSpan whole, DateSpan days) => days.To < whole.To ? new(days, days.To) : Whole(days);
}

/// <summary>What the values of some days add up to.</summary>
/// <param name="Amount">Their amounts.</param>
/// <param name="Issued">The invoices issued, also those cancelled since.</param>
internal readonly record struct Totals(decimal Amount, int Issued)
{
    /// <summary>The figure <paramref name="measure"/>, one that adds up.</summary>
    public decimal Value(Measure measure) => measure.IsCount ? Issued : Amount;
}

/// <summary>The sums of a period with what its average is made of.</summary>
/// <param name="All">Every value.</param>
/// <param name="Standing">Of the invoices issued in the period those that were not cancelled since, with what they were made out for (<see cref="Fact.Stands"/>).</param>
internal readonly record struct Figure(Totals All, Totals Standing)
{
    /// <summary>Of the invoices issued in the period those cancelled since.</summary>
    public int Cancelled => All.Issued - Standing.Issued;

    /// <summary>The figure <paramref name="measure"/>; null for an average without an invoice.</summary>
    public decimal? Of(Measure measure) => measure.Name switch
    {
        ReportMeasures.Average => Standing.Issued > 0 ? Domain.Rounding.Commercial(Standing.Amount / Standing.Issued) : null,
        _ => All.Value(measure),
    };
}

/// <summary>A period beside those it is compared with.</summary>
/// <param name="Now">All of it, with what is dated ahead of today.</param>
/// <param name="ToDate">Up to today while it runs, else all of it: this is what is compared (<see cref="ComparedDays.ToDate"/>).</param>
/// <param name="Previous">The period before, up to the same day (<see cref="ComparedDays.Previous"/>).</param>
/// <param name="LastYear">The same one a year earlier, up to the same day (<see cref="ComparedDays.LastYear"/>).</param>
internal sealed record Comparison(Figure Now, Figure ToDate, Figure Previous, Figure LastYear);

/// <summary>A point of a series with its sums.</summary>
/// <param name="Bucket">The point.</param>
/// <param name="Now">All of it, with what is dated ahead of today.</param>
/// <param name="ToDate">What of it is compared: all of it, or what is comparable by today while the series runs.</param>
/// <param name="Earlier">What it is compared with, the same time a year earlier; null for a point after the last day that is compared.</param>
internal sealed record PointSums(PeriodBucket Bucket, Totals Now, Totals ToDate, Totals? Earlier)
{
    /// <summary>The figure <paramref name="measure"/> of the point; null for one that lies ahead of <paramref name="today"/> unless something is dated there already.</summary>
    public decimal? ValueOf(Measure measure, DateOnly today) => Now.Value(measure) is var value && value == 0m && Bucket.Span.From > today ? null : value;
}

/// <summary>The sums of a group (a customer, an item, a tax case with its rate): of the period, of its days up to today while it runs, and of the one it is compared with.</summary>
internal sealed record GroupSums(Guid? Id, string? TaxCase, decimal? TaxPercent, decimal Quantity, Totals Now, Totals ToDate, Totals Earlier);

/// <summary>
/// The sums over <c>reports.Fact</c>, worked out by the database: per kind, per point of a series, per customer, item and tax case. Only values in one currency are
/// added up, that of the company; what is in another one is counted (<see cref="LeftOutAsync"/>). The company comes from the query filter of the context.
/// </summary>
internal sealed class FactQueries(ReportScope scope)
{
    /// <summary>The values of <paramref name="kind"/> in <paramref name="currency"/> that <paramref name="filter"/> leaves.</summary>
    public IQueryable<Fact> Facts(FactKind kind, string currency, FactFilter? filter = null)
    {
        var facts = scope.Db.Fact.AsNoTracking().Where(f => f.Kind == kind && f.Currency == currency);
        if (filter?.ContactId is { } contact)
        {
            facts = facts.Where(f => f.ContactAppId == contact);
        }

        if (filter?.ItemId is { } item)
        {
            facts = facts.Where(f => f.ItemAppId == item);
        }

        return filter?.TaxCase is { } tax ? facts.Where(f => f.TaxCase == tax) : facts;
    }

    /// <summary>
    /// The sums of every kind in <paramref name="kinds"/> over <paramref name="span"/>, over its days up to <paramref name="today"/> while it runs, and over
    /// <paramref name="before"/> and <paramref name="yearBefore"/>, with one query. Only an amount can take something back, so only amounts wait for the day they are comparable.
    /// </summary>
    public async Task<IReadOnlyDictionary<FactKind, Comparison>> TotalsAsync(
        IReadOnlyCollection<FactKind> kinds, string currency, DateSpan span, DateOnly today, ComparedDays before, ComparedDays yearBefore, CancellationToken ct)
    {
        var (toDate, until) = ComparedDays.ToDate(span, today);
        var (previous, previousUntil) = before;
        var (lastYear, lastYearUntil) = yearBefore;
        var sums = await scope.Db.Fact.AsNoTracking()
            .Where(f => kinds.Contains(f.Kind) && f.Currency == currency)
            .Where(f => (f.FactDate >= span.From && f.FactDate <= span.To) || (f.FactDate >= previous.From && f.FactDate <= previous.To) || (f.FactDate >= lastYear.From && f.FactDate <= lastYear.To))
            .GroupBy(f => f.Kind)
            .Select(g => new
            {
                g.Key,
                SpanAmount = g.Sum(f => f.FactDate >= span.From && f.FactDate <= span.To ? f.Amount : 0m),
                SpanIssued = g.Sum(f => f.FactDate >= span.From && f.FactDate <= span.To && f.Documents > 0 ? 1 : 0),
                SpanBilled = g.Sum(f => f.FactDate >= span.From && f.FactDate <= span.To && f.Stands ? f.Amount : 0m),
                SpanStanding = g.Sum(f => f.FactDate >= span.From && f.FactDate <= span.To && f.Stands && f.Documents > 0 ? 1 : 0),
                ToDateAmount = g.Sum(f => f.FactDate >= toDate.From && f.FactDate <= toDate.To && f.ComparedFrom <= until ? f.Amount : 0m),
                ToDateIssued = g.Sum(f => f.FactDate >= toDate.From && f.FactDate <= toDate.To && f.Documents > 0 ? 1 : 0),
                ToDateBilled = g.Sum(f => f.FactDate >= toDate.From && f.FactDate <= toDate.To && f.Stands ? f.Amount : 0m),
                ToDateStanding = g.Sum(f => f.FactDate >= toDate.From && f.FactDate <= toDate.To && f.Stands && f.Documents > 0 ? 1 : 0),
                PreviousAmount = g.Sum(f => f.FactDate >= previous.From && f.FactDate <= previous.To && f.ComparedFrom <= previousUntil ? f.Amount : 0m),
                PreviousIssued = g.Sum(f => f.FactDate >= previous.From && f.FactDate <= previous.To && f.Documents > 0 ? 1 : 0),
                PreviousBilled = g.Sum(f => f.FactDate >= previous.From && f.FactDate <= previous.To && f.Stands ? f.Amount : 0m),
                PreviousStanding = g.Sum(f => f.FactDate >= previous.From && f.FactDate <= previous.To && f.Stands && f.Documents > 0 ? 1 : 0),
                LastYearAmount = g.Sum(f => f.FactDate >= lastYear.From && f.FactDate <= lastYear.To && f.ComparedFrom <= lastYearUntil ? f.Amount : 0m),
                LastYearIssued = g.Sum(f => f.FactDate >= lastYear.From && f.FactDate <= lastYear.To && f.Documents > 0 ? 1 : 0),
                LastYearBilled = g.Sum(f => f.FactDate >= lastYear.From && f.FactDate <= lastYear.To && f.Stands ? f.Amount : 0m),
                LastYearStanding = g.Sum(f => f.FactDate >= lastYear.From && f.FactDate <= lastYear.To && f.Stands && f.Documents > 0 ? 1 : 0),
            })
            .ToListAsync(ct);
        var found = sums.ToDictionary(s => s.Key, s => new Comparison(
            new Figure(new Totals(s.SpanAmount, s.SpanIssued), new Totals(s.SpanBilled, s.SpanStanding)),
            new Figure(new Totals(s.ToDateAmount, s.ToDateIssued), new Totals(s.ToDateBilled, s.ToDateStanding)),
            new Figure(new Totals(s.PreviousAmount, s.PreviousIssued), new Totals(s.PreviousBilled, s.PreviousStanding)),
            new Figure(new Totals(s.LastYearAmount, s.LastYearIssued), new Totals(s.LastYearBilled, s.LastYearStanding))));
        return kinds.Distinct().ToDictionary(k => k, k => found.GetValueOrDefault(k) ?? new Comparison(default, default, default, default));
    }

    /// <summary>What <paramref name="facts"/> add up to in <paramref name="days"/>.</summary>
    public static async Task<Totals> TotalAsync(IQueryable<Fact> facts, ComparedDays days, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var (span, until) = days;
        var sum = await facts.Where(f => f.FactDate >= span.From && f.FactDate <= span.To && f.ComparedFrom <= until)
            .GroupBy(_ => 1)
            .Select(g => new { Amount = g.Sum(f => f.Amount), Issued = g.Sum(f => f.Documents > 0 ? 1 : 0) })
            .FirstOrDefaultAsync(ct);
        return sum is null ? default : new Totals(sum.Amount, sum.Issued);
    }

    /// <summary>
    /// <paramref name="facts"/> per point of <paramref name="span"/>, with the same time a year earlier in <paramref name="earlier"/> (all of it or the days up to today a year ago)
    /// when there is one. The database adds up per month (or per day for days and weeks); here the few sums only go to their points.
    /// </summary>
    public async Task<IReadOnlyList<PointSums>> SeriesAsync(IQueryable<Fact> facts, DateSpan span, PeriodGrain grain, DateOnly today, ComparedDays? earlier, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var stretch = ComparedDays.ToDate(span, today) with { Span = span };
        var months = grain is PeriodGrain.Month or PeriodGrain.Quarter;
        IReadOnlyList<DaySums> now;
        IReadOnlyList<DaySums> then = [];
        if (earlier is not { } before || before.Span.To < before.Span.From)
        {
            (now, earlier) = (await PerDayAsync(facts, stretch, stretch, months, ct), null);
        }
        else if (before.Span.To < span.From)
        {
            // two stretches that do not overlap are one query
            var rows = (await PerDayAsync(facts, before, stretch, months, ct)).ToLookup(r => r.Later);
            (now, then) = ([.. rows[true]], [.. rows[false]]);
        }
        else
        {
            now = await PerDayAsync(facts, stretch, stretch, months, ct);
            then = await PerDayAsync(facts, before, before, months, ct);
        }

        return
        [
            .. PeriodRules.Buckets(span, grain, scope.FiscalStart).Select(b =>
            {
                var (all, toDate) = Sum(now, b.Span);
                return new PointSums(b, all, toDate, earlier is { Span.To: var last } && b.LastYear is { } year && year.From <= last ? Sum(then, year).ToDate : null);
            }),
        ];
    }

    /// <summary>
    /// The largest customers or items of <paramref name="facts"/> in <paramref name="span"/>, with their sums up to <paramref name="today"/> and in <paramref name="earlier"/> as well
    /// when there is one; one that only had something then is among them. <paramref name="named"/> leaves out the values without a customer or an item.
    /// </summary>
    public static async Task<IReadOnlyList<GroupSums>> LargestAsync(
        IQueryable<Fact> facts, bool items, bool count, DateSpan span, DateOnly today, ComparedDays? earlier, bool named, int take, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var groups = Within(facts, span, earlier?.Span ?? span).Where(f => !named || (items ? f.ItemAppId : f.ContactAppId) != null).GroupBy(f => items ? f.ItemAppId : f.ContactAppId);
        var sums = Sums(groups, span, ComparedDays.ToDate(span, today), earlier ?? ComparedDays.Whole(span));
        sums = count
            ? sums.OrderByDescending(s => s.Issued).ThenByDescending(s => s.IssuedThen).ThenBy(s => s.Key)
            : sums.OrderByDescending(s => s.Amount).ThenByDescending(s => s.AmountThen).ThenBy(s => s.Key);
        return [.. (await sums.Take(take).ToListAsync(ct)).Select(s => new GroupSums(s.Key, null, null, s.Quantity, s.Now, s.ToDate, earlier is null ? default : s.Then))];
    }

    /// <summary>The sums of <paramref name="facts"/> per tax case and rate, the largest first.</summary>
    public static async Task<IReadOnlyList<GroupSums>> TaxCasesAsync(IQueryable<Fact> facts, DateSpan span, DateOnly today, ComparedDays? earlier, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var groups = Within(facts, span, earlier?.Span ?? span).GroupBy(f => new { f.TaxCase, f.TaxPercent });
        return
        [
            .. (await Sums(groups, span, ComparedDays.ToDate(span, today), earlier ?? ComparedDays.Whole(span)).ToListAsync(ct))
                .Select(s => new GroupSums(null, s.Key.TaxCase, s.Key.TaxPercent, s.Quantity, s.Now, s.ToDate, earlier is null ? default : s.Then))
                .OrderByDescending(s => s.Now.Amount).ThenByDescending(s => s.Earlier.Amount).ThenBy(s => s.TaxCase, StringComparer.Ordinal).ThenByDescending(s => s.TaxPercent),
        ];
    }

    /// <summary>How many documents of <paramref name="kinds"/> in <paramref name="span"/> are in another currency than <paramref name="currency"/>.</summary>
    public Task<int> LeftOutAsync(IReadOnlyCollection<FactKind> kinds, string currency, DateSpan span, FactFilter? filter, CancellationToken ct)
    {
        var facts = scope.Db.Fact.AsNoTracking().Where(f => kinds.Contains(f.Kind) && f.Currency != currency && f.FactDate >= span.From && f.FactDate <= span.To);
        if (filter is not null)
        {
            facts = facts.Where(f => (filter.ContactId == null || f.ContactAppId == filter.ContactId)
                && (filter.ItemId == null || f.ItemAppId == filter.ItemId)
                && (filter.TaxCase == null || f.TaxCase == filter.TaxCase));
        }

        return facts.Select(f => f.DocumentAppId).Distinct().CountAsync(ct);
    }

    /// <summary>
    /// The name each of these customers has now, for one who may read contacts. One that was deleted, or all of them while the module contacts is off, is called as its latest document
    /// says that the one who acts may see, whatever the period. A payment, a credit note and a cancellation carry the name of the document they belong to, which may be years old: they
    /// only count for one who has nothing else.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, string>> ContactNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var names = (await scope.Services.GetRequiredService<IContactReader>().FindManyAsync(ids, ct)).ToDictionary(c => c.AppId, c => c.Name);
        var gone = ids.Where(id => !names.ContainsKey(id)).ToList();
        if (gone.Count == 0)
        {
            return names;
        }

        var written = await Seen()
            .Where(f => f.ContactAppId != null && gone.Contains(f.ContactAppId.Value) && f.ContactName != null)
            .GroupBy(f => f.ContactAppId!.Value)
            .Select(g => new
            {
                Id = g.Key,
                Name = g.OrderByDescending(f => f.Step == Fact.Made && f.Kind != FactKind.Payment && f.DocumentType != InvoicingDocuments.CreditNote)
                    .ThenByDescending(f => f.FactDate).ThenByDescending(f => f.Id).Select(f => f.ContactName).First(),
            })
            .ToListAsync(ct);
        written.ForEach(n => names[n.Id] = n.Name!);
        return names;
    }

    /// <summary>
    /// The newest number and name of each of these items: those of its latest invoice or order the one who acts may see. One made from another document has the names of that one.
    /// An expense has the words of the supplier: they count only for an item that was never sold.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, (string? Number, string? Name)>> ItemNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, (string?, string?)>();
        }

        var names = await Seen()
            .Where(f => f.ItemAppId != null && ids.Contains(f.ItemAppId.Value))
            .GroupBy(f => f.ItemAppId!.Value)
            .Select(g => new
            {
                Id = g.Key,
                Number = g.OrderByDescending(f => f.Kind != FactKind.Expense).ThenByDescending(f => f.Step == Fact.Made && f.DocumentType != InvoicingDocuments.CreditNote)
                    .ThenByDescending(f => f.FactDate).ThenByDescending(f => f.Id).Select(f => f.ItemNumber).First(),
                Name = g.OrderByDescending(f => f.Kind != FactKind.Expense).ThenByDescending(f => f.Step == Fact.Made && f.DocumentType != InvoicingDocuments.CreditNote)
                    .ThenByDescending(f => f.FactDate).ThenByDescending(f => f.Id).Select(f => f.ItemName).First(),
            })
            .ToListAsync(ct);
        return names.ToDictionary(n => n.Id, n => (n.Number, n.Name));
    }

    /// <summary>The values of the kinds the one who acts may see.</summary>
    private IQueryable<Fact> Seen()
    {
        var kinds = scope.Kinds();
        return scope.Db.Fact.AsNoTracking().Where(f => kinds.Contains(f.Kind));
    }

    private static (Totals All, Totals ToDate) Sum(IEnumerable<DaySums> days, DateSpan span)
    {
        var (amount, issued, amountToDate, issuedToDate) = (0m, 0, 0m, 0);
        foreach (var day in days.Where(d => span.Contains(d.Day)))
        {
            amount += day.All.Amount;
            issued += day.All.Issued;
            amountToDate += day.ToDate.Amount;
            issuedToDate += day.ToDate.Issued;
        }

        return (new Totals(amount, issued), new Totals(amountToDate, issuedToDate));
    }

    /// <summary>The sums per day of two stretches, or per month: then on the first day of the month that lies in the stretch.</summary>
    private static async Task<IReadOnlyList<DaySums>> PerDayAsync(IQueryable<Fact> facts, ComparedDays earlier, ComparedDays later, bool months, CancellationToken ct)
    {
        var ((first, firstUntil), (second, secondUntil)) = (earlier, later);
        var rows = facts.Where(f => (f.FactDate >= first.From && f.FactDate <= first.To) || (f.FactDate >= second.From && f.FactDate <= second.To));
        IQueryable<KeySums<TKey>> PerKey<TKey>(IQueryable<IGrouping<TKey, Fact>> groups) => groups.Select(g => new KeySums<TKey>
        {
            Key = g.Key,
            Amount = g.Sum(f => f.Amount),
            Issued = g.Sum(f => f.Documents > 0 ? 1 : 0),
            AmountToDate = g.Sum(f => f.ComparedFrom <= (f.FactDate >= second.From ? secondUntil : firstUntil) ? f.Amount : 0m),
            IssuedToDate = g.Sum(f => f.Documents > 0 && f.ComparedFrom <= (f.FactDate >= second.From ? secondUntil : firstUntil) ? 1 : 0),
        });
        if (!months)
        {
            return [.. (await PerKey(rows.GroupBy(f => f.FactDate)).ToListAsync(ct)).Select(s => new DaySums(s.Key >= second.From, s.Key, s.Now, s.ToDate))];
        }

        return
        [
            .. (await PerKey(rows.GroupBy(f => new { Later = f.FactDate >= second.From, f.FactDate.Year, f.FactDate.Month })).ToListAsync(ct)).Select(s =>
            {
                var day = new DateOnly(s.Key.Year, s.Key.Month, 1);
                var from = s.Key.Later ? second.From : first.From;
                return new DaySums(s.Key.Later, day < from ? from : day, s.Now, s.ToDate);
            }),
        ];
    }

    private static IQueryable<Fact> Within(IQueryable<Fact> facts, DateSpan span, DateSpan before) =>
        facts.Where(f => (f.FactDate >= span.From && f.FactDate <= span.To) || (f.FactDate >= before.From && f.FactDate <= before.To));

    private static IQueryable<KeySums<TKey>> Sums<TKey>(IQueryable<IGrouping<TKey, Fact>> groups, DateSpan span, ComparedDays now, ComparedDays earlier)
    {
        var ((toDate, until), (before, beforeUntil)) = (now, earlier);
        return groups.Select(g => new KeySums<TKey>
        {
            Key = g.Key,
            Quantity = g.Sum(f => f.FactDate >= span.From && f.FactDate <= span.To ? f.Quantity : 0m),
            Amount = g.Sum(f => f.FactDate >= span.From && f.FactDate <= span.To ? f.Amount : 0m),
            Issued = g.Sum(f => f.FactDate >= span.From && f.FactDate <= span.To && f.Documents > 0 ? 1 : 0),
            AmountToDate = g.Sum(f => f.FactDate >= toDate.From && f.FactDate <= toDate.To && f.ComparedFrom <= until ? f.Amount : 0m),
            IssuedToDate = g.Sum(f => f.FactDate >= toDate.From && f.FactDate <= toDate.To && f.Documents > 0 ? 1 : 0),
            AmountThen = g.Sum(f => f.FactDate >= before.From && f.FactDate <= before.To && f.ComparedFrom <= beforeUntil ? f.Amount : 0m),
            IssuedThen = g.Sum(f => f.FactDate >= before.From && f.FactDate <= before.To && f.Documents > 0 ? 1 : 0),
        });
    }

    /// <summary>The sums of a day or a month: everything, and what of it is comparable by the last day of its stretch.</summary>
    private sealed record DaySums(bool Later, DateOnly Day, Totals All, Totals ToDate);

    private sealed class KeySums<TKey>
    {
        public required TKey Key { get; init; }

        public decimal Quantity { get; init; }

        public decimal Amount { get; init; }

        public int Issued { get; init; }

        public decimal AmountToDate { get; init; }

        public int IssuedToDate { get; init; }

        public decimal AmountThen { get; init; }

        public int IssuedThen { get; init; }

        public Totals Now => new(Amount, Issued);

        public Totals ToDate => new(AmountToDate, IssuedToDate);

        public Totals Then => new(AmountThen, IssuedThen);
    }
}
