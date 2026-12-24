using System.Data;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Reports;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Reports.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Reports.Business;

/// <summary>
/// Fills <c>reports.Fact</c>, from an event or by reading everything anew. What a document brings follows from the document alone, so writing is comparing: a
/// step of a document that is there already and says the same stays as it is, anything else is put in its place. One writer per company at a time
/// (<see cref="HoldAsync"/>), so an event and a rebuild that meet at the same document write it once. A step is never taken away, and an invoice that was cancelled stays so:
/// a rebuild that read a document before it was cancelled leaves alone what the cancellation wrote, and so does the event of the issue when it comes last. Everything of a company
/// is read by one at a time too (<see cref="ReadAllAsync"/>).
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
    /// Reads every document of the modules that are on and writes what is missing or different; null when the company is being read already, then nothing is done. It leaves a mark
    /// before and after (<see cref="ReadMark"/>), so a read that was cut off is known and <see cref="ReadJob"/> does it again. While it runs it holds the advisory lock of its session, so
    /// a read that is at work is told from one that was cut off: the lock is gone with the connection, however the server ended.
    /// </summary>
    public async Task<RebuildDto?> ReadAllAsync(CancellationToken ct)
    {
        var db = scope.Db;
        var key = LockKey("read");
        db.ChangeTracker.Clear();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            // it never waits, so it is not cancelled either: nobody would know whether the lock was taken
            if (!(await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock(hashtextextended({key}, 0)) AS \"Value\"").ToListAsync(CancellationToken.None)).Single())
            {
                return null;
            }

            try
            {
                var round = await OpenAsync(ct);
                var done = await ReadAsync(null, ct);

                // unless somebody wants it read once more (OpenAsync): then this one is not the last
                var now = scope.Host.Clock.GetUtcNow().UtcDateTime;
                await db.ReadMark.Where(m => m.Round == round).ExecuteUpdateAsync(s => s.SetProperty(m => m.DoneDate, now), ct);
                return done;
            }
            finally
            {
                if (db.Database.GetDbConnection().State == ConnectionState.Open)
                {
                    await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock(hashtextextended({key}, 0))", CancellationToken.None);
                }
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Reads the documents of the modules that are on, or only of <paramref name="moduleId"/>, and writes what is missing or different. It works as the system of the company: the
    /// figures are the same whoever has them read. What came from a module that is off stays: its documents did not change.
    /// </summary>
    public async Task<RebuildDto> ReadAsync(string? moduleId, CancellationToken ct)
    {
        using var system = scope.Host.RunAs(BizActor.System(scope.RequireCompany()));
        var sources = Sources().Where(s => (moduleId is null || s.ModuleId == moduleId) && scope.IsOn(s.ModuleId)).ToList();
        var windows = sources.Count == 0 ? [] : await WindowsAsync(ct);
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

    /// <summary>Whether everything was read, so the figures are complete.</summary>
    public Task<bool> IsReadAsync(CancellationToken ct) => scope.Db.ReadMark.AsNoTracking().AnyAsync(m => m.DoneDate != null, ct);

    /// <summary>
    /// Marks that everything is still to be read; returns the round a reader closes when it is through. A read that is at work then no longer closes it, and <see cref="ReadJob"/>
    /// reads once more.
    /// </summary>
    public async Task<int> OpenAsync(CancellationToken ct)
    {
        var db = scope.Db;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await HoldAsync(ct);
        var mark = await db.ReadMark.SingleOrDefaultAsync(ct);
        if (mark is null)
        {
            db.Add(mark = new ReadMark());
        }

        mark.Round++;
        mark.DoneDate = null;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return mark.Round;
    }

    /// <summary>Every source, each asked of the contracts of the module that is on in the company that acts.</summary>
    private IReadOnlyList<FactSource> Sources() =>
    [
        new RevenueSource(scope.Services.GetRequiredService<IInvoiceReader>()),
        new OrderSource(scope.Services.GetRequiredService<IDocuments>(), scope),
        new PaymentFacts(scope.Services.GetRequiredService<IReceivablesReader>()),
        new ExpenseSource(scope.Services.GetRequiredService<IPurchaseInvoiceReader>()),
    ];

    /// <summary>
    /// The days in pieces, so a company with many years is not read at once: a quarter each from the oldest to the newest invoice, order or supplier invoice, and everything before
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

        if (scope.IsOn(ModuleIds.Purchasing))
        {
            types.AddRange([PurchasingDocuments.Invoice, PurchasingDocuments.CreditNote]);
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
                var stands = there.All(f => f.Stands) && step.Facts.All(f => f.Stands);
                var rows = db.Fact.Where(f => f.Kind == kind && f.DocumentAppId == step.DocumentId && f.Step == step.Step);
                if (there.Count == step.Facts.Count && there.Zip(step.Facts).All(p => p.First.Says(p.Second)))
                {
                    // an invoice that was cancelled keeps its rows and with them its place among the others of its day: the newest name goes by it
                    if (there.Any(f => f.Stands != stands))
                    {
                        await rows.ExecuteUpdateAsync(s => s.SetProperty(f => f.Stands, stands), ct);
                        changed.Add(step.DocumentId);
                    }

                    continue;
                }

                foreach (var fact in step.Facts)
                {
                    fact.Stands = stands;
                }

                await rows.ExecuteDeleteAsync(ct);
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
        var key = LockKey("facts");
        await scope.Db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }

    /// <summary>What the lock over <paramref name="what"/> of the company is called.</summary>
    private string LockKey(string what) => scope.Db.DatabaseSchema + ":" + scope.RequireCompany().ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + what;
}

/// <summary>
/// An invoice, a credit note, an order, a payment or a supplier invoice was made or taken back: its single values follow (<see cref="FactCollector.HandleAsync"/>). The same event may
/// come twice, late or in another order.
/// </summary>
internal sealed class FactHandler(FactCollector collector) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct) => collector.HandleAsync(envelope, ct);
}

/// <summary>
/// Reads everything while that is still to be done: the module was switched on and the server stopped before all was read, or a core module came with an update and its start was cut
/// off. The first look is right after a start. Everything read, it is one small question; while somebody reads, it leaves that to them.
/// </summary>
internal sealed class ReadJob(FactCollector collector) : IModuleJob
{
    /// <summary>The pause before the next try when reading failed.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    public async Task RunAsync(CancellationToken ct)
    {
        if (!await collector.IsReadAsync(ct))
        {
            await collector.ReadAllAsync(ct);
        }
    }
}

/// <summary>Another module was switched on: what happened there in the meantime nobody told, so it is read.</summary>
internal sealed class SourceEnabledHandler(FactCollector collector) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        // the module itself is not among the sources: switching it on reads everything (ReportsModule.OnEnabledAsync)
        await collector.ReadAsync(envelope.DataAs<ModuleEventPayload>().ModuleId, ct);
    }
}
