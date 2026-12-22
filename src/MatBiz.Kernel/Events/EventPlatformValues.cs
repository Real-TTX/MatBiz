using MatBiz.Contracts.Events;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Events;

/// <summary>
/// The events for the platform (C-01): the tiles <c>pendingEvents</c> (waiting in every outbox) and <c>failedWebhooks</c> (deliveries given up), and
/// <c>degraded</c> while an event has waited longer than <see cref="Late"/>. Over every company, as the system.
/// </summary>
internal sealed class EventPlatformValues(IBizHost host, IEventTopology topology, IServiceProvider services, KernelDbContext db) : IPlatformStateSource, IPlatformHealthSource
{
    /// <summary>An event that waits longer than this makes MatBiz <c>degraded</c>.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromHours(1);

    public string Module => string.Empty;

    public async Task<IReadOnlyList<PlatformValue>> ReadAsync(CancellationToken ct = default)
    {
        var (pending, late) = await WaitingAsync(ct);
        var failed = 0;
        foreach (var company in await db.Set<Company>().AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct))
        {
            using (host.RunAs(BizActor.System(company)))
            {
                failed += await db.Set<WebhookDelivery>().CountAsync(d => d.State == DeliveryState.Failed, ct);
            }
        }

        return
        [
            new("pendingEvents", "platform.Value.PendingEvents", PlatformValueKinds.Number, "activity", (long)pending) { Level = late > 0 ? "warn" : null },
            new("failedWebhooks", "platform.Value.FailedWebhooks", PlatformValueKinds.Number, "plug", (long)failed, WarnAbove: 0),
        ];
    }

    public async Task<IReadOnlyList<PlatformProblem>> CheckAsync(CancellationToken ct = default)
    {
        var (_, late) = await WaitingAsync(ct);
        return late > 0 ? [new PlatformProblem("events", "platform.Health.EventsLate", late)] : [];
    }

    /// <summary>How many events wait in every outbox, and how many of them longer than <see cref="Late"/>.</summary>
    private async Task<(int Pending, int Late)> WaitingAsync(CancellationToken ct)
    {
        var before = host.Clock.GetUtcNow().UtcDateTime - Late;
        int pending = 0, late = 0;
        foreach (var outbox in topology.Outboxes)
        {
            var rows = ((BizDbContext)services.GetRequiredService(outbox.ContextType)).OutboxMessage.AsNoTracking().Where(m => m.ProcessedDate == null);
            pending += await rows.CountAsync(ct);
            late += await rows.CountAsync(m => m.OccurredDate < before, ct);
        }

        return (pending, late);
    }
}
