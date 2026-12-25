using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// Which returns there are to do: every period that is over and has none, and every kept one nobody handed in. The page <c>/tax</c> opens the oldest of them, "Zu erledigen" shows them all
/// (<see cref="ReturnTodoSource"/>).
/// </summary>
internal sealed class DueReturns(TaxScope scope, TaxReader reader)
{
    /// <summary>The last period that is over, of the length the company chose.</summary>
    public async Task<TaxPeriod> LastAsync(CancellationToken ct) => TaxPeriod.Of(await scope.TodayAsync(ct), scope.PeriodKind).Previous;

    /// <summary>
    /// The periods, the oldest first; none where MatBiz has no form for the country. A company that never kept a return is asked for none of its past (<see cref="ReturnPeriods.First"/>) and only from
    /// its first document on; a small business only for periods in which it owes tax itself.
    /// </summary>
    public async Task<IReadOnlyList<TaxPeriod>> ListAsync(CancellationToken ct)
    {
        var last = await LastAsync(ct);
        if (await scope.FormAsync(last.Year, ct) is null)
        {
            return [];
        }

        var rows = await scope.Db.Return.AsNoTracking().Select(r => new { r.Year, r.Period, r.Sequence, r.State }).ToListAsync(ct);
        var kept = rows.GroupBy(r => (r.Year, r.Period))
            .Select(g => (Period: TaxPeriod.FromKey(g.Key.Year, g.Key.Period), g.OrderByDescending(r => r.Sequence).First().State)).ToList();
        var periods = kept.Select(k => k.Period).ToList();

        // from the oldest return on, so a hole between two of them is seen
        var from = periods.Count > 0 ? periods.Min(p => p.First) : (await FirstAsync(ct)).First;
        var open = ReturnPeriods.Open(from, last, periods);
        var known = (await RemindedAsync(ct)).Where(p => p.Last <= last.Last && !periods.Any(p.Overlaps) && !open.Any(p.Overlaps)).ToList();
        if ((await scope.CompanyAsync(ct)).SmallBusiness)
        {
            open = await OwingAsync([.. known, .. open], ct);
        }
        else
        {
            open = [.. known, .. periods.Count > 0 ? open : await FromFirstDocumentAsync(open, ct)];
        }

        return [.. kept.Where(k => k.State != VatReturnState.Submitted).Select(k => k.Period).Concat(open).OrderBy(p => p.First).ThenBy(p => p.Last)];
    }

    private async Task<TaxPeriod> FirstAsync(CancellationToken ct)
    {
        var today = await scope.TodayAsync(ct);
        var since = await scope.Services.GetRequiredService<ModuleSwitchService>().OnSinceAsync(ModuleIds.Tax, ct) is { } utc
            ? DateOnly.FromDateTime(HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), (await scope.CompanyAsync(ct)).TimeZone))
            : today;
        return ReturnPeriods.First(since < today ? since : today, scope.PeriodKind, scope.DueDay, scope.Extension);
    }

    /// <summary>The periods that have an open point already: they keep it until they are covered, whatever became of the day the module was switched on.</summary>
    private async Task<List<TaxPeriod>> RemindedAsync(CancellationToken ct)
    {
        using var system = scope.Host.RunAs(BizActor.System(scope.RequireCompany()));
        var todos = scope.Services.GetRequiredService<ITodos>();
        var found = new List<TaxPeriod>();
        for (var page = 1; ; page++)
        {
            var points = await todos.ListAsync(new TodoQuery(TodoState.Open, Page: page, PageSize: 500), ct);
            foreach (var key in points.Items.Select(t => t.Key).OfType<string>().Where(k => k.StartsWith(ReturnTodoSource.Kind + ":", StringComparison.Ordinal)))
            {
                if (TaxPeriod.TryParse(key[(ReturnTodoSource.Kind.Length + 1)..], out var period))
                {
                    found.Add(period);
                }
            }

            if (page * points.PageSize >= points.Matching)
            {
                return found;
            }
        }
    }

    /// <summary><paramref name="periods"/> from the first one on that has a document; a company without any has nothing to hand in.</summary>
    private async Task<IReadOnlyList<TaxPeriod>> FromFirstDocumentAsync(IReadOnlyList<TaxPeriod> periods, CancellationToken ct)
    {
        for (var i = 0; i < periods.Count; i++)
        {
            if ((await reader.ReadAsync(periods[i].First, periods[i].Last, ct: ct)).Documents > 0)
            {
                return [.. periods.Skip(i)];
            }
        }

        return [];
    }

    /// <summary>Those of <paramref name="periods"/> in which the company bought something whose tax it owes itself.</summary>
    private async Task<IReadOnlyList<TaxPeriod>> OwingAsync(IReadOnlyList<TaxPeriod> periods, CancellationToken ct)
    {
        if (periods.Count == 0)
        {
            return [];
        }

        var bought = await scope.Services.GetRequiredService<IPurchaseInvoiceReader>().ApprovedAsync(periods.Min(p => p.First), periods.Max(p => p.Last), PurchaseInvoiceDate.TaxDay, ct);
        var days = bought.Where(b => b.Taxes.Any(t => t.SelfAssessedTax != 0m)).Select(b => b.TaxDay).ToList();
        return [.. periods.Where(p => days.Exists(d => d >= p.First && d <= p.Last))];
    }
}
