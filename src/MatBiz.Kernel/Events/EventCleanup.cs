using MatBiz.Contracts.Events;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Events;

/// <summary>
/// Keeps the tables of the delivery small (the dispatcher runs it once a day): events every handler had, with their receipts, and finished
/// webhook deliveries after <see cref="Keep"/>; given-up events stay visible for <see cref="KeepGivenUp"/>. Pending rows are never removed.
/// </summary>
public sealed class EventCleanup
{
    /// <summary>How long a delivered event and a finished delivery stay.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(14);

    /// <summary>How long a given-up event stays (on the page "Events", to be delivered again).</summary>
    public static readonly TimeSpan KeepGivenUp = TimeSpan.FromDays(90);

    private const int Batch = 1000;

    private readonly IServiceScopeFactory _scopes;
    private readonly IEventTopology _topology;
    private readonly TimeProvider _clock;

    public EventCleanup(IServiceScopeFactory scopes, IEventTopology topology, TimeProvider clock)
    {
        _scopes = scopes;
        _topology = topology;
        _clock = clock;
    }

    /// <summary>Removes what is old enough; returns how many rows went (outbox rows, receipts and deliveries).</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var done = now - Keep;
        var givenUp = now - KeepGivenUp;
        var removed = 0;
        foreach (var outbox in _topology.Outboxes)
        {
            removed += await CleanOutboxAsync(outbox, done, givenUp, ct);
        }

        foreach (var company in await CompaniesAsync(ct))
        {
            await using var scope = _scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
            {
                removed += await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<WebhookDelivery>()
                    .Where(d => d.State != DeliveryState.Pending && d.UpdateDate < done)
                    .ExecuteDeleteAsync(ct);
            }
        }

        return removed;
    }

    private async Task<int> CleanOutboxAsync(OutboxDefinition outbox, DateTime done, DateTime givenUp, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        using var system = scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null));
        var db = (BizDbContext)scope.ServiceProvider.GetRequiredService(outbox.ContextType);
        var kernel = scope.ServiceProvider.GetRequiredService<KernelDbContext>();
        var removed = 0;
        while (true)
        {
            // a delivered event has no error; a given-up one keeps its last error
            var rows = await db.OutboxMessage.AsNoTracking()
                .Where(m => m.ProcessedDate != null
                            && ((m.LastError == null && m.ProcessedDate < done) || (m.LastError != null && m.ProcessedDate < givenUp)))
                .OrderBy(m => m.Id)
                .Take(Batch)
                .Select(m => new { m.Id, m.EventId })
                .ToListAsync(ct);
            if (rows.Count == 0)
            {
                return removed;
            }

            var eventIds = rows.Select(r => r.EventId).ToList();
            var ids = rows.Select(r => r.Id).ToList();
            removed += await kernel.Set<EventReceipt>().Where(r => eventIds.Contains(r.EventId)).ExecuteDeleteAsync(ct);
            removed += await db.OutboxMessage.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync(ct);
            if (rows.Count < Batch)
            {
                return removed;
            }
        }
    }

    private async Task<List<long>> CompaniesAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
        {
            return await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<Company>().AsNoTracking()
                .OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        }
    }
}
