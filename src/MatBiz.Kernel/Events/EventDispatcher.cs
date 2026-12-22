using System.Text.Json;
using MatBiz.Contracts.Events;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Events;

/// <summary>
/// Delivers the events of every outbox (the kernel's and each module's, <see cref="IEventTopology.Outboxes"/>) to the handlers of the modules
/// that are on in the company of the event, and queues them for the webhooks of that company (port of generation 2). At least once: an event
/// whose handler fails is tried again later (<see cref="Backoff"/>) and given up after <see cref="MaxAttempts"/>; a retry runs only the
/// handlers without an <see cref="EventReceipt"/>. A handler of a module that is off is skipped and gets the event never (its
/// <c>OnEnabledAsync</c> catches up); the webhooks still get it while the publishing module is on. Once a day it also runs
/// <see cref="EventCleanup"/>.
/// </summary>
public sealed class EventDispatcher : BackgroundService
{
    /// <summary>After this many failed attempts an event is given up (<c>ProcessedDate</c> set, <c>LastError</c> kept).</summary>
    public const int MaxAttempts = 8;

    /// <summary>How many due rows of one outbox a pass takes, oldest first.</summary>
    public const int BatchSize = 50;

    /// <summary>The longest error an outbox row keeps.</summary>
    public const int LastErrorLength = 2000;

    private readonly IServiceScopeFactory _scopes;
    private readonly IEventTopology _topology;
    private readonly EventParties _parties;
    private readonly TimeProvider _clock;
    private readonly ILogger<EventDispatcher> _logger;
    private readonly SemaphoreSlim _pass = new(1, 1);
    private DateTimeOffset _nextCleanup = DateTimeOffset.MinValue;

    // the parties are internal, so the constructor is too: the kernel registers a factory
    internal EventDispatcher(IServiceScopeFactory scopes, IEventTopology topology, EventParties parties, TimeProvider clock, ILogger<EventDispatcher> logger)
    {
        _scopes = scopes;
        _topology = topology;
        _parties = parties;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>The pause before attempt <paramref name="attempt"/> + 1 after attempt <paramref name="attempt"/> failed: 15 s doubled each time, at most an hour.</summary>
    public static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Min(3600, 15 * Math.Pow(2, Math.Max(1, attempt) - 1)));

    /// <summary>
    /// Delivers what is due in every outbox once and returns how many events were handled (the tests call it directly). A pass that is running
    /// (the background one) is waited for, so that after this call everything that was due is delivered.
    /// </summary>
    public async Task<int> DispatchOnceAsync(CancellationToken ct = default)
    {
        await _pass.WaitAsync(ct);
        try
        {
            var total = 0;
            foreach (var outbox in _topology.Outboxes)
            {
                total += await DrainAsync(outbox, ct);
            }

            return total;
        }
        finally
        {
            _pass.Release();
        }
    }

    /// <summary>The envelope of an outbox row: the keys of company and person become the ids outside the database.</summary>
    internal static EventEnvelope ToEnvelope(OutboxMessage message, string source, Guid? companyId, Guid? personId)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var payload = JsonDocument.Parse(string.IsNullOrWhiteSpace(message.Payload) ? "{}" : message.Payload);
        return new EventEnvelope(
            message.EventId,
            message.Type,
            message.Version,
            DateTime.SpecifyKind(message.OccurredDate, DateTimeKind.Utc),
            companyId,
            personId,
            source,
            message.CorrelationId,
            payload.RootElement.Clone());
    }

    /// <summary>The name a handler is known by in <see cref="EventReceipt"/>: module, a slash, the full name of its type (at most 200).</summary>
    internal static string HandlerKey(EventSubscription subscription)
    {
        var key = subscription.ModuleId + "/" + (subscription.HandlerType.FullName ?? subscription.HandlerType.Name);
        return key.Length > EventReceipt.HandlerLength ? key[..EventReceipt.HandlerLength] : key;
    }

    /// <summary>The actor an event is handled as: the system, in the company, for the person and with the correlation of the row.</summary>
    internal static BizActor ActorOf(OutboxMessage message)
    {
        var system = BizActor.System(message.CompanyId);
        return system with { PersonId = message.PersonId, CorrelationId = message.CorrelationId ?? system.CorrelationId };
    }

    public override void Dispose()
    {
        _pass.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), _clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                var count = 0;
                try
                {
                    count = await DispatchOnceAsync(stoppingToken);
                    await CleanUpWhenDueAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "The event dispatcher failed; it tries again at the next tick");
                }

                await Task.Delay(count > 0 ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(2), _clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // the application is stopping
        }
    }

    private async Task CleanUpWhenDueAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (now < _nextCleanup)
        {
            return;
        }

        _nextCleanup = now.AddDays(1);
        await using var scope = _scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
        {
            var removed = await scope.ServiceProvider.GetRequiredService<EventCleanup>().RunAsync(ct);
            if (removed > 0)
            {
                _logger.LogInformation("Removed {Count} old events, receipts and webhook deliveries", removed);
            }
        }
    }

    private async Task<int> DrainAsync(OutboxDefinition outbox, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var host = scope.ServiceProvider.GetRequiredService<IBizHost>();
        using var system = host.RunAs(BizActor.System(companyId: null));
        var db = (BizDbContext)scope.ServiceProvider.GetRequiredService(outbox.ContextType);
        var now = _clock.GetUtcNow().UtcDateTime;
        var batch = await db.OutboxMessage
            .Where(m => m.ProcessedDate == null && (m.NextAttemptDate == null || m.NextAttemptDate <= now))
            .OrderBy(m => m.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        foreach (var message in batch)
        {
            var error = await DeliverAsync(message, outbox.Source, ct);
            var at = _clock.GetUtcNow().UtcDateTime;
            if (error is null)
            {
                message.ProcessedDate = at;
                message.NextAttemptDate = null;
                message.LastError = null;
            }
            else
            {
                message.Attempts++;
                message.LastError = error.Length > LastErrorLength ? error[..LastErrorLength] : error;
                if (message.Attempts >= MaxAttempts)
                {
                    message.ProcessedDate = at;
                    message.NextAttemptDate = null;
                    _logger.LogError("Event {Type} {Id} was given up after {Attempts} attempts: {Error}", message.Type, message.EventId, message.Attempts, error);
                }
                else
                {
                    message.NextAttemptDate = at + Backoff(message.Attempts);
                    _logger.LogWarning("Event {Type} {Id} failed (attempt {Attempts}): {Error}", message.Type, message.EventId, message.Attempts, error);
                }
            }

            // one row at a time: a pass that stops in the middle has handed out nothing twice that it already marked
            await db.SaveChangesAsync(ct);
        }

        return batch.Count;
    }

    /// <summary>Hands one event to the handlers that still miss it and queues it for the webhooks. Returns the errors, or null.</summary>
    private async Task<string?> DeliverAsync(OutboxMessage message, string source, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var kernel = services.GetRequiredService<KernelDbContext>();
        using var actor = services.GetRequiredService<IBizHost>().RunAs(ActorOf(message));
        var errors = new List<string>();

        EventEnvelope envelope;
        try
        {
            var (company, person) = await _parties.ResolveAsync(kernel, services, message.CompanyId, message.PersonId, ct);
            envelope = ToEnvelope(message, source, company, person);
        }
        catch (JsonException ex)
        {
            return "payload: " + ex.Message;
        }

        var companyId = message.CompanyId;
        var subscriptions = _topology.Subscriptions
            .Where(s => s.EventType == "*" || string.Equals(s.EventType, envelope.Type, StringComparison.Ordinal))
            .Where(s => companyId is null || _topology.IsEnabled(s.ModuleId, companyId))
            .ToList();
        if (subscriptions.Count > 0)
        {
            var done = await kernel.Set<EventReceipt>().AsNoTracking()
                .Where(r => r.EventId == message.EventId)
                .Select(r => r.Handler)
                .ToListAsync(ct);
            foreach (var subscription in subscriptions)
            {
                var key = HandlerKey(subscription);
                if (done.Contains(key, StringComparer.Ordinal))
                {
                    continue;
                }

                try
                {
                    var handler = (IEventHandler)services.GetRequiredService(subscription.HandlerType);
                    await handler.HandleAsync(envelope, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    errors.Add($"{subscription.ModuleId}/{subscription.HandlerType.Name}: {ex.Message}");
                    continue;
                }

                kernel.ChangeTracker.Clear();
                kernel.Add(new EventReceipt { EventId = message.EventId, Handler = key, HandledDate = _clock.GetUtcNow().UtcDateTime });
                await kernel.SaveChangesAsync(ct);
            }
        }

        if (companyId is not null && _topology.IsEnabled(source, companyId))
        {
            try
            {
                kernel.ChangeTracker.Clear();
                await QueueWebhooksAsync(kernel, envelope, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                errors.Add("webhooks: " + ex.Message);
            }
        }

        return errors.Count == 0 ? null : string.Join(" | ", errors);
    }

    /// <summary>Queues <paramref name="envelope"/> for every active webhook of the actor's company that wants it and does not have it yet.</summary>
    private static async Task QueueWebhooksAsync(KernelDbContext db, EventEnvelope envelope, CancellationToken ct)
    {
        // the company filter shows the webhooks of the event's company only (the actor works in it)
        var hooks = (await db.Set<WebhookSubscription>().AsNoTracking().Where(w => w.IsActive).ToListAsync(ct))
            .Where(w => w.Wants(envelope.Type))
            .ToList();
        if (hooks.Count == 0)
        {
            return;
        }

        var ids = hooks.Select(h => h.Id).ToList();
        var queued = await db.Set<WebhookDelivery>().AsNoTracking()
            .Where(d => d.EventId == envelope.Id && d.SubscriptionId != null && ids.Contains(d.SubscriptionId.Value))
            .Select(d => d.SubscriptionId!.Value)
            .ToListAsync(ct);
        var json = envelope.ToJson();
        var added = false;
        foreach (var hook in hooks.Where(h => !queued.Contains(h.Id)))
        {
            db.Add(new WebhookDelivery { SubscriptionId = hook.Id, EventId = envelope.Id, EventType = envelope.Type, Payload = json });
            added = true;
        }

        if (added)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
