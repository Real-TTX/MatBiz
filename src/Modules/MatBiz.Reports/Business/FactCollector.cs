using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Reports;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Reports.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Reports.Business;

/// <summary>
/// Fills <c>reports.Fact</c>, from an event or by reading everything anew. What a document brings follows from the document alone, so writing is comparing: a
/// step of a document that is there already and says the same stays as it is, anything else is put in its place. One writer per company at a time
/// (<see cref="HoldAsync"/>), so an event and a rebuild that meet at the same document write it once. A step is never taken away: a rebuild that read an order
/// before it was cancelled leaves alone what the cancellation wrote.
/// </summary>
internal sealed class FactCollector(ReportScope scope)
{
    /// <summary>How many steps of documents are compared and written in one transaction.</summary>
    private const int BatchSize = 200;

    /// <summary>What the module <paramref name="envelope"/> comes from has to say, written down.</summary>
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        foreach (var source in Sources().Where(s => s.Hears(envelope.Type)))
        {
            await WriteAsync(await source.OfAsync(envelope, ct), ct);
        }
    }

    /// <summary>
    /// Reads every document of the modules that are on (or only of <paramref name="moduleId"/>) and writes what is missing or different. It works as the system
    /// of the company: the figures are the same whoever has them read. What came from a module that is off stays: its documents did not change.
    /// </summary>
    public async Task<RebuildDto> RebuildAsync(string? moduleId, CancellationToken ct)
    {
        var company = scope.RequireCompany();
        using (scope.Host.RunAs(BizActor.System(company)))
        {
            var sources = Sources().Where(s => (moduleId is null || s.ModuleId == moduleId) && scope.IsOn(s.ModuleId)).ToList();
            if (sources.Count == 0)
            {
                return new RebuildDto(0, 0);
            }

            var windows = await WindowsAsync(ct);
            var (documents, changed) = (0, 0);
            foreach (var source in sources)
            {
                foreach (var window in windows)
                {
                    var steps = await source.ReadAsync(window, ct);
                    documents += steps.Select(s => s.DocumentId).Distinct().Count();
                    foreach (var batch in steps.Chunk(BatchSize))
                    {
                        changed += await WriteAsync(batch, ct);
                    }
                }
            }

            return new RebuildDto(documents, changed);
        }
    }

    /// <summary>Every source, each asked of the contracts of the module that is on in the company that acts.</summary>
    private IReadOnlyList<FactSource> Sources() =>
    [
        new RevenueSource(scope.Services.GetRequiredService<IInvoiceReader>()),
        new OrderSource(scope.Services.GetRequiredService<IDocuments>(), scope),
        new PaymentFacts(scope.Services.GetRequiredService<IReceivablesReader>()),
    ];

    /// <summary>
    /// The days in pieces, so a company with many years is not read at once: a quarter each from the oldest to the newest invoice or order, and everything before
    /// and after in one piece each (a payment can be older than the first invoice). A company without a document is one piece.
    /// </summary>
    private async Task<IReadOnlyList<DateSpan>> WindowsAsync(CancellationToken ct)
    {
        var documents = scope.Services.GetRequiredService<IDocuments>();
        var days = new List<DateOnly>();
        var types = new List<string>();
        if (scope.IsOn(ModuleIds.Invoicing))
        {
            types.AddRange([InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote]);
        }

        if (scope.IsOn(ModuleIds.Sales))
        {
            types.Add(SalesDocuments.Order);
        }

        foreach (var backwards in types.Count == 0 ? [] : new[] { false, true })
        {
            var query = new DocumentQuery(types[0], Page: new PageQuery(1, 1), Sort: DocumentSorts.Date, Descending: backwards) { AlsoTypes = [.. types.Skip(1)] };
            days.AddRange((await documents.ListAsync(query, ct)).Items.Select(d => d.DocumentDate));
        }

        if (days.Count == 0)
        {
            return [new DateSpan(DateOnly.MinValue, DateOnly.MaxValue)];
        }

        var first = PeriodRules.Of(PeriodKind.Quarter, days.Min());
        var last = days.Max();
        var windows = new List<DateSpan>();
        if (first.From > DateOnly.MinValue)
        {
            windows.Add(new DateSpan(DateOnly.MinValue, first.From.AddDays(-1)));
        }

        var window = first;
        while (window.From <= last && windows.Count < 1000)
        {
            windows.Add(window);
            window = PeriodRules.Of(PeriodKind.Quarter, window.To.AddDays(1));
        }

        windows.Add(new DateSpan(window.From, DateOnly.MaxValue));
        return windows;
    }

    /// <summary>Writes <paramref name="steps"/> in one transaction; how many documents had nothing there or something else.</summary>
    private async Task<int> WriteAsync(IReadOnlyCollection<FactStep> steps, CancellationToken ct)
    {
        if (steps.Count == 0)
        {
            return 0;
        }

        var db = scope.Db;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await HoldAsync(ct);
        var ids = steps.Select(s => s.DocumentId).Distinct().ToList();
        var stored = (await db.Fact.AsNoTracking().Where(f => ids.Contains(f.DocumentAppId)).ToListAsync(ct))
            .GroupBy(f => (f.Kind, f.DocumentAppId, f.Step))
            .ToDictionary(g => g.Key, g => g.OrderBy(f => f.Part).ToList());
        var changed = new HashSet<Guid>();
        foreach (var step in steps)
        {
            var kind = step.Facts[0].Kind;
            if (stored.GetValueOrDefault((kind, step.DocumentId, step.Step)) is { } there)
            {
                if (there.Count == step.Facts.Count && there.Zip(step.Facts).All(p => p.First.Says(p.Second)))
                {
                    continue;
                }

                await db.Fact.Where(f => f.Kind == kind && f.DocumentAppId == step.DocumentId && f.Step == step.Step).ExecuteDeleteAsync(ct);
            }

            db.AddRange(step.Facts);
            changed.Add(step.DocumentId);
        }

        if (changed.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return changed.Count;
    }

    /// <summary>Holds the values of the company until the end of the transaction: whoever writes them waits here.</summary>
    private async Task HoldAsync(CancellationToken ct)
    {
        var db = scope.Db;
        var key = db.DatabaseSchema + ":" + scope.RequireCompany().ToString(System.Globalization.CultureInfo.InvariantCulture) + ":facts";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }
}

/// <summary>
/// An invoice, a credit note, an order or a payment was made or taken back: its single values follow (<see cref="FactCollector.HandleAsync"/>). The same event may
/// come twice, late or in another order.
/// </summary>
internal sealed class FactHandler(FactCollector collector) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct) => collector.HandleAsync(envelope, ct);
}

/// <summary>Another module was switched on: what happened there in the meantime nobody told, so it is read.</summary>
internal sealed class SourceEnabledHandler(FactCollector collector) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        // the module itself is not among the sources: switching it on reads everything (ReportsModule.OnEnabledAsync)
        await collector.RebuildAsync(envelope.DataAs<ModuleEventPayload>().ModuleId, ct);
    }
}
