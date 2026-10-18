using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Data;
using MatBiz.Sdk.Events;
using MatBiz.Web.Configuration;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Platform;

/// <summary>
/// Delivers the events of every outbox (the platform's and each module's) to the event handlers of the modules that are on in the tenant of the event,
/// and queues them for the webhooks of that tenant. At least once: an event whose handler fails is tried again later (with a growing pause) and given up
/// after <see cref="MaxAttempts"/>; a handler must tolerate the same event twice (<see cref="EventEnvelope.Id"/>).
/// </summary>
public sealed class EventDispatcher(IServiceScopeFactory scopes, ModuleRegistry registry, TimeProvider clock, ILogger<EventDispatcher> logger) : BackgroundService
{
    public const int MaxAttempts = 8;

    private const int BatchSize = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                var count = 0;
                try
                {
                    count = await DispatchOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The event dispatcher failed; it tries again at the next tick.");
                }

                await Task.Delay(count > 0 ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the application is stopping
        }
    }

    /// <summary>One pass at a time: two passes would read the same messages and deliver them twice (and a caller would not see the other's work done).</summary>
    private readonly SemaphoreSlim _pass = new(1, 1);

    /// <summary>
    /// Delivers what is due in every outbox once; returns how many events were handled (the tests call it directly). A pass that is running (the
    /// background one) is waited for, so that after this call everything that was due is delivered.
    /// </summary>
    public async Task<int> DispatchOnceAsync(CancellationToken ct)
    {
        await _pass.WaitAsync(ct);
        try
        {
            var total = await DrainAsync(typeof(PlatformDbContext), PlatformCoreModule.ModuleId, ct);
            foreach (var module in registry.Modules)
            {
                foreach (var database in module.Description.Databases)
                {
                    total += await DrainAsync(database.ContextType, module.Id, ct);
                }
            }

            return total;
        }
        finally
        {
            _pass.Release();
        }
    }

    private async Task<int> DrainAsync(Type contextType, string source, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = (ModuleDbContext)scope.ServiceProvider.GetRequiredService(contextType);
        var now = clock.GetUtcNow().UtcDateTime;
        var batch = await db.OutboxMessage
            .Where(m => m.ProcessedDate == null && (m.NextAttemptDate == null || m.NextAttemptDate <= now))
            .OrderBy(m => m.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        foreach (var message in batch)
        {
            var envelope = ToEnvelope(message, source);
            var error = await DeliverAsync(envelope, ct);
            if (error is null)
            {
                message.ProcessedDate = clock.GetUtcNow().UtcDateTime;
                message.LastError = null;
                continue;
            }

            message.Attempts++;
            message.LastError = error.Length > 2000 ? error[..2000] : error;
            if (message.Attempts >= MaxAttempts)
            {
                message.ProcessedDate = clock.GetUtcNow().UtcDateTime;
                logger.LogError("Event {Type} {Id} was given up after {Attempts} attempts: {Error}", message.Type, message.EventId, message.Attempts, error);
            }
            else
            {
                message.NextAttemptDate = clock.GetUtcNow().UtcDateTime + Backoff(message.Attempts);
                logger.LogWarning("Event {Type} {Id} failed (attempt {Attempts}): {Error}", message.Type, message.EventId, message.Attempts, error);
            }
        }

        if (batch.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return batch.Count;
    }

    /// <summary>
    /// Delivers the stored events of <paramref name="eventTypes"/> of one tenant once more, oldest first, to the handlers of one module only (no other
    /// module, no webhook): a module that was switched on later builds its read model from what happened before. Only types the module subscribes
    /// to are delivered; its handlers must take an event twice without harm (they do, by contract). Returns how many events were delivered.
    /// </summary>
    public async Task<int> ReplayAsync(string moduleId, IReadOnlyCollection<string> eventTypes, long tenantId, CancellationToken ct)
    {
        if (registry.Find(moduleId) is not { } module || !registry.IsEnabled(moduleId, tenantId))
        {
            return 0;
        }

        var subscriptions = module.Description.Subscriptions;
        var wanted = eventTypes.Where(t => subscriptions.Any(s => s.EventType == "*" || s.EventType == t)).ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0)
        {
            return 0;
        }

        var owners = registry.Events.Where(e => wanted.Contains(e.Type)).Select(e => e.ModuleId).ToHashSet(StringComparer.Ordinal);
        var outboxes = new List<(Type Context, string Source)>();
        if (owners.Contains(PlatformCoreModule.ModuleId))
        {
            outboxes.Add((typeof(PlatformDbContext), PlatformCoreModule.ModuleId));
        }

        outboxes.AddRange(registry.Modules.Where(m => owners.Contains(m.Id)).SelectMany(m => m.Description.Databases.Select(d => (d.ContextType, m.Id))));
        var count = 0;
        foreach (var (contextType, source) in outboxes)
        {
            long after = 0;
            while (true)
            {
                List<OutboxMessage> batch;
                using (var read = scopes.CreateScope())
                {
                    var db = (ModuleDbContext)read.ServiceProvider.GetRequiredService(contextType);
                    batch = await db.OutboxMessage.AsNoTracking()
                        .Where(m => m.TenantId == tenantId && m.Id > after && wanted.Contains(m.Type))
                        .OrderBy(m => m.Id)
                        .Take(500)
                        .ToListAsync(ct);
                }

                if (batch.Count == 0)
                {
                    break;
                }

                foreach (var message in batch)
                {
                    var envelope = ToEnvelope(message, source);
                    using var scope = scopes.CreateScope();
                    using var actor = scope.ServiceProvider.GetRequiredService<IPlatformContext>().RunAs(envelope.UserId, tenantId, "Erneute Zustellung " + envelope.Type);
                    foreach (var subscription in subscriptions.Where(s => s.EventType == "*" || s.EventType == envelope.Type))
                    {
                        try
                        {
                            await ((IEventHandler)scope.ServiceProvider.GetRequiredService(subscription.HandlerType)).HandleAsync(envelope, ct);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            logger.LogWarning(ex, "Replaying {Type} {Id} to {Module} failed.", envelope.Type, envelope.Id, moduleId);
                        }
                    }

                    count++;
                }

                after = batch[^1].Id;
            }
        }

        return count;
    }

    public static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Min(3600, 15 * Math.Pow(2, attempt - 1)));

    public static EventEnvelope ToEnvelope(OutboxMessage message, string source)
    {
        using var payload = JsonDocument.Parse(string.IsNullOrWhiteSpace(message.Payload) ? "{}" : message.Payload);
        return new EventEnvelope(
            message.EventId,
            message.Type,
            message.Version,
            DateTime.SpecifyKind(message.OccurredDate, DateTimeKind.Utc),
            message.TenantId,
            message.UserId,
            source,
            message.CorrelationId,
            payload.RootElement.Clone());
    }

    /// <summary>Hands one event to its handlers and queues it for the webhooks. Returns the errors of the handlers, or null.</summary>
    private async Task<string?> DeliverAsync(EventEnvelope envelope, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var platform = scope.ServiceProvider.GetRequiredService<IPlatformContext>();
        using var actor = platform.RunAs(envelope.UserId, envelope.TenantId, "Ereignis " + envelope.Type);
        var errors = new List<string>();

        var subscriptions = registry.Modules
            .Where(m => envelope.TenantId is null || registry.IsEnabled(m.Id, envelope.TenantId))
            .SelectMany(m => m.Description.Subscriptions)
            .Where(s => s.EventType == "*" || s.EventType == envelope.Type);

        foreach (var subscription in subscriptions)
        {
            try
            {
                var handler = (IEventHandler)scope.ServiceProvider.GetRequiredService(subscription.HandlerType);
                await handler.HandleAsync(envelope, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"{subscription.ModuleId}/{subscription.HandlerType.Name}: {ex.Message}");
            }
        }

        if (envelope.TenantId is not null)
        {
            try
            {
                await QueueWebhooksAsync(scope.ServiceProvider.GetRequiredService<PlatformDbContext>(), envelope, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add("webhooks: " + ex.Message);
            }
        }

        return errors.Count == 0 ? null : string.Join(" | ", errors);
    }

    private static async Task QueueWebhooksAsync(PlatformDbContext db, EventEnvelope envelope, CancellationToken ct)
    {
        // The tenant filter of the context shows the webhooks of the event's tenant only (the actor runs in it).
        var hooks = (await db.WebhookSubscription.Where(w => w.IsActive).ToListAsync(ct)).Where(w => w.Wants(envelope.Type)).ToList();
        if (hooks.Count == 0)
        {
            return;
        }

        var ids = hooks.Select(h => h.Id).ToList();
        var queued = await db.WebhookDelivery.Where(d => d.EventId == envelope.Id && ids.Contains(d.SubscriptionId)).Select(d => d.SubscriptionId).ToListAsync(ct);
        var json = envelope.ToJson();
        foreach (var hook in hooks.Where(h => !queued.Contains(h.Id)))
        {
            db.WebhookDelivery.Add(new WebhookDelivery
            {
                SubscriptionId = hook.Id,
                TenantId = hook.TenantId,
                EventId = envelope.Id,
                EventType = envelope.Type,
                Payload = json,
            });
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Sends the queued webhook deliveries: a POST with the event as JSON, signed with the secret of the webhook. A receiver checks
/// <c>X-MatBiz-Signature: sha256=HEX(HMAC-SHA256(secret, timestamp + "." + body))</c> with <c>X-MatBiz-Timestamp</c> (and refuses old timestamps).
/// A failed delivery is tried again (1, 5, 30 minutes, 2 and 12 hours) and given up after six attempts.
/// </summary>
public sealed class WebhookSender(IServiceScopeFactory scopes, IHttpClientFactory clients, SecretProtector secrets, TimeProvider clock, ILogger<WebhookSender> logger)
    : BackgroundService
{
    public const string ClientName = "webhooks";

    private static readonly TimeSpan[] Pauses =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(12)];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                var sent = 0;
                try
                {
                    sent = await SendDueAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The webhook sender failed; it tries again at the next tick.");
                }

                await Task.Delay(sent > 0 ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the application is stopping
        }
    }

    public async Task<int> SendDueAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        var due = await db.WebhookDelivery.IgnoreQueryFilters()
            .Include(d => d.Subscription)
            .Where(d => d.State == DeliveryState.Pending && (d.NextAttemptDate == null || d.NextAttemptDate <= now))
            .OrderBy(d => d.Id)
            .Take(20)
            .ToListAsync(ct);

        foreach (var delivery in due)
        {
            await SendAsync(delivery, ct);
        }

        if (due.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return due.Count;
    }

    private async Task SendAsync(WebhookDelivery delivery, CancellationToken ct)
    {
        var hook = delivery.Subscription;
        if (hook is null || hook.UpdateState == UpdateState.Deleted || !hook.IsActive)
        {
            delivery.State = DeliveryState.Failed;
            delivery.LastError = "Der Webhook ist gelöscht oder ausgeschaltet.";
            return;
        }

        delivery.Attempts++;
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, hook.Url)
        {
            Content = new StringContent(delivery.Payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-MatBiz-Event", delivery.EventType);
        request.Headers.Add("X-MatBiz-Delivery", delivery.EventId.ToString());
        request.Headers.Add("X-MatBiz-Timestamp", timestamp);
        request.Headers.Add("X-MatBiz-Signature", WebhookSignature.Sign(secrets.Unprotect(hook.SecretProtected), timestamp, delivery.Payload));

        try
        {
            using var response = await clients.CreateClient(ClientName).SendAsync(request, ct);
            delivery.LastStatusCode = (int)response.StatusCode;
            hook.LastStatusCode = (int)response.StatusCode;
            hook.LastDeliveryDate = clock.GetUtcNow().UtcDateTime;
            if (response.IsSuccessStatusCode)
            {
                delivery.State = DeliveryState.Delivered;
                delivery.DeliveredDate = hook.LastDeliveryDate;
                delivery.LastError = null;
                hook.FailedInRow = 0;
                return;
            }

            Fail(delivery, hook, $"HTTP {(int)response.StatusCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Fail(delivery, hook, ex.Message);
        }
    }

    private void Fail(WebhookDelivery delivery, WebhookSubscription hook, string error)
    {
        delivery.LastError = error;
        hook.FailedInRow++;
        if (delivery.Attempts > Pauses.Length)
        {
            delivery.State = DeliveryState.Failed;
            logger.LogWarning("Webhook {Hook} gave up on {Event} {Id}: {Error}", hook.Id, delivery.EventType, delivery.EventId, error);
            return;
        }

        delivery.NextAttemptDate = clock.GetUtcNow().UtcDateTime + Pauses[delivery.Attempts - 1];
    }
}

/// <summary>The signature of a webhook delivery (and how a receiver checks it).</summary>
public static class WebhookSignature
{
    public static string Sign(string secret, string timestamp, string body)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(timestamp + "." + body));
        return "sha256=" + Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool Verify(string secret, string timestamp, string body, string? signature)
        => signature is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(secret, timestamp, body)), Encoding.ASCII.GetBytes(signature));

    /// <summary>A new secret for a webhook: 32 random bytes, Base64 without padding.</summary>
    public static string NewSecret() => "whsec_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>The replay of stored events for the modules (<see cref="IEventReplay"/>), in the active tenant.</summary>
public sealed class EventReplay(EventDispatcher dispatcher, IPlatformContext platform) : IEventReplay
{
    public Task<int> ReplayAsync(string moduleId, IReadOnlyCollection<string> eventTypes, CancellationToken ct = default)
        => platform.TenantId is { } tenant ? dispatcher.ReplayAsync(moduleId, eventTypes, tenant, ct) : Task.FromResult(0);
}
