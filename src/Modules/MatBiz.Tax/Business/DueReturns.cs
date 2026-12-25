using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Todos;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// Which returns there are to do: the rule is <see cref="ReturnPeriods.DueAsync"/>, here it gets the returns, the documents and the settings of the company. The page <c>/tax</c> opens the oldest of
/// them, "Zu erledigen" shows them all (<see cref="ReturnTodoSource"/>).
/// </summary>
internal sealed class DueReturns(TaxScope scope, TaxReader reader)
{
    /// <summary>The last period that is over, of the length the company chose.</summary>
    public async Task<TaxPeriod> LastAsync(CancellationToken ct) => TaxPeriod.Of(await scope.TodayAsync(ct), scope.PeriodKind).Previous;

    /// <summary>
    /// The periods, the oldest first; none where MatBiz has no form for the country. A company that never kept a return is asked for none of its past (<see cref="ReturnPeriods.First"/>) and only from
    /// its first document on; a small business only for periods in which it owes tax (<see cref="OwingAsync"/>).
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
            .Select(g => new KeptPeriod(TaxPeriod.FromKey(g.Key.Year, g.Key.Period), g.OrderByDescending(r => r.Sequence).First().State == VatReturnState.Submitted)).ToList();
        var today = await scope.TodayAsync(ct);
        var smallBusiness = (await scope.CompanyAsync(ct)).SmallBusiness;

        // from the oldest return on, so a hole between two of them is seen
        var start = kept.Count > 0 ? kept.Min(k => k.Period.First) : await StartAsync(today, smallBusiness, ct);

        // who is no small business hands in every period, also one with nothing in it
        return await ReturnPeriods.DueAsync(today, scope.PeriodKind, start, kept, await RemindedAsync(ct), open => smallBusiness ? OwingAsync(open, ct) : Task.FromResult(open));
    }

    /// <summary>
    /// The first day that counts for a company without a return: of its first period (<see cref="ReturnPeriods.First"/>), for one that is no small business of the first period from there on that has a
    /// document. Without any there is nothing to hand in: today.
    /// </summary>
    private async Task<DateOnly> StartAsync(DateOnly today, bool smallBusiness, CancellationToken ct)
    {
        var since = await scope.Services.GetRequiredService<ModuleSwitchService>().OnSinceAsync(ModuleIds.Tax, ct) is { } utc
            ? DateOnly.FromDateTime(HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), (await scope.CompanyAsync(ct)).TimeZone))
            : today;
        var first = ReturnPeriods.First(since < today ? since : today, scope.PeriodKind, scope.DueDay, scope.Extension);
        if (smallBusiness)
        {
            return first.First;
        }

        for (var period = first; period.Last < today; period = period.Next)
        {
            if ((await reader.ReadAsync(period.First, period.Last, ct: ct)).Documents > 0)
            {
                return period.First;
            }
        }

        return today;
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

    /// <summary>
    /// Those of <paramref name="periods"/> a small business has to hand in: it bought something whose tax it owes itself, or its sales carry tax (from before it was one), also in a margin no invoice states
    /// or nobody knows yet. An invoice that was cancelled and what took it back are nothing; what is taxed where the goods go belongs to the one-stop shop.
    /// </summary>
    private async Task<IReadOnlyList<TaxPeriod>> OwingAsync(IReadOnlyList<TaxPeriod> periods, CancellationToken ct)
    {
        var bought = await scope.Services.GetRequiredService<IPurchaseInvoiceReader>().ApprovedAsync(periods.Min(p => p.First), periods.Max(p => p.Last), PurchaseInvoiceDate.TaxDay, ct);
        var days = bought.Where(b => b.State != PurchaseInvoiceStates.Cancelled && b.Kind != DocumentKind.Cancellation && b.Taxes.Any(t => t.SelfAssessedTax != 0m)).Select(b => b.TaxDay).ToList();
        var profile = await scope.ProfileAsync(ct);
        var margins = scope.Services.GetRequiredService<IMarginReader>();
        var owing = new List<TaxPeriod>();
        foreach (var period in periods)
        {
            if (days.Exists(d => d >= period.First && d <= period.Last)
                || (await reader.SalesAsync(period.First, period.Last, ct)).Where(e => profile.Case(e.TaxCase) is not { RateRule: TaxRateRule.Destination })
                    .GroupBy(e => (e.TaxCase, e.Percent)).Any(g => g.Sum(e => e.Tax) != 0m)
                || (await margins.TotalsAsync(period.First, period.Last, InvoiceDateKind.TaxDay, ct) is var totals && (totals.Rates.Any(r => r.MarginVat != 0m) || totals.Missing.Any(m => m.RatePercent != 0m))))
            {
                owing.Add(period);
            }
        }

        return owing;
    }
}
