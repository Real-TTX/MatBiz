using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Security;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Events;

/// <summary>An address a module sends events to by itself (an action of a rule, E-14), with the secret it signs with.</summary>
/// <param name="Url">The address (<c>http</c> or <c>https</c>).</param>
/// <param name="Secret">The secret of <c>X-MatBiz-Signature</c>.</param>
public sealed record WebhookTarget(string Url, string Secret);

/// <summary>
/// The kernel's queue of webhooks for targets of the modules (E-14): a module never calls a receiver itself, inside the delivery of events or
/// a transaction. It queues the envelope here, and <see cref="WebhookSender"/> sends it like the company's webhooks (signature, 10 seconds,
/// no redirects, pauses of 1, 5, 30 minutes, 2 and 12 hours) with the header <c>Idempotency-Key</c>. A delivery that is given up is reported to
/// the <see cref="IWebhookOrigin"/> of its origin.
/// </summary>
public interface IWebhookQueue
{
    /// <summary>
    /// Queues <paramref name="envelope"/> for <paramref name="target"/> in the actor's company; the same <paramref name="idempotencyKey"/> again
    /// queues nothing and answers the first delivery, unless that one ended as failed: then it is queued once more (attempts from zero) with this
    /// target and this envelope, as when a step is run again by hand.
    /// </summary>
    /// <returns>The id of the delivery.</returns>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    Task<Guid> EnqueueAsync(WebhookTarget target, EventEnvelope envelope, string idempotencyKey, string origin, CancellationToken ct = default);

    /// <summary>The deliveries of <paramref name="ids"/> in the actor's company, by id (those that are gone are left out).</summary>
    Task<IReadOnlyDictionary<Guid, WebhookDeliveryDto>> FindAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>
    /// Ends the deliveries of <paramref name="origin"/> in the actor's company whose key starts with <paramref name="keyPrefix"/> and that still
    /// wait: failed with <paramref name="reason"/>, their envelope and secret emptied (a rule switched off, changed or deleted).
    /// </summary>
    /// <returns>How many were ended.</returns>
    Task<int> CancelAsync(string origin, string keyPrefix, string reason, CancellationToken ct = default);
}

/// <summary>
/// What a module learns about the deliveries it queued in <see cref="IWebhookQueue"/> under its <see cref="Origin"/>: the sender calls it once
/// when one is given up after its last attempt, in the company of the delivery as its system, while the module is on there. Registered with
/// <c>services.AddScoped&lt;IWebhookOrigin, T&gt;()</c>.
/// </summary>
public interface IWebhookOrigin
{
    /// <summary>The origin it answers for (the id of its module).</summary>
    string Origin { get; }

    /// <summary>The delivery <paramref name="deliveryId"/> of <paramref name="idempotencyKey"/> was given up.</summary>
    Task GivenUpAsync(string idempotencyKey, Guid deliveryId, WebhookDeliveryDto delivery, CancellationToken ct);
}

/// <summary><see cref="IWebhookQueue"/> on <c>kernel.WebhookDelivery</c> (rows with <c>Url</c> instead of a subscription).</summary>
internal sealed class WebhookQueue(IBizHost host, KernelDbContext db, ISecretProtector secrets) : IWebhookQueue
{
    public async Task<Guid> EnqueueAsync(WebhookTarget target, EventEnvelope envelope, string idempotencyKey, string origin, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);
        if (host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        var key = idempotencyKey.Length > WebhookDelivery.KeyLength ? idempotencyKey[..WebhookDelivery.KeyLength] : idempotencyKey;
        if (await db.Set<WebhookDelivery>().FirstOrDefaultAsync(d => d.IdempotencyKey == key, ct) is { } existing)
        {
            if (existing.State == DeliveryState.Failed)
            {
                // the step runs again (a retry by hand): the call goes out once more, to the address and with the secret of now
                existing.State = DeliveryState.Pending;
                existing.Attempts = 0;
                existing.NextAttemptDate = null;
                existing.LastStatusCode = null;
                existing.LastError = null;
                existing.Url = target.Url;
                existing.SecretProtected = secrets.Protect(target.Secret);
                existing.Payload = envelope.ToJson();
                await db.SaveChangesAsync(ct);
            }

            return existing.AppId;
        }

        var delivery = new WebhookDelivery
        {
            AppId = Guid.CreateVersion7(),
            Url = target.Url,
            SecretProtected = secrets.Protect(target.Secret),
            IdempotencyKey = key,
            Origin = origin.Length > WebhookDelivery.OriginLength ? origin[..WebhookDelivery.OriginLength] : origin,
            EventId = envelope.Id,
            EventType = envelope.Type,
            Payload = envelope.ToJson(),
        };
        db.Add(delivery);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // the same key at the same moment: the other one won
            db.ChangeTracker.Clear();
            return await db.Set<WebhookDelivery>().AsNoTracking().Where(d => d.IdempotencyKey == key).Select(d => (Guid?)d.AppId).FirstOrDefaultAsync(ct)
                   ?? throw new InvalidOperationException("A webhook delivery with this key vanished.");
        }

        return delivery.AppId;
    }

    public async Task<IReadOnlyDictionary<Guid, WebhookDeliveryDto>> FindAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (host.Actor.CompanyId is null || ids.Count == 0)
        {
            return new Dictionary<Guid, WebhookDeliveryDto>();
        }

        var rows = await db.Set<WebhookDelivery>().AsNoTracking().Where(d => ids.Contains(d.AppId)).ToListAsync(ct);
        return rows.ToDictionary(d => d.AppId, WebhookService.ToDto);
    }

    public Task<int> CancelAsync(string origin, string keyPrefix, string reason, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPrefix);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return host.Actor.CompanyId is null ? Task.FromResult(0) : EndAsync(db, origin, keyPrefix, reason, host.Clock.GetUtcNow().UtcDateTime, ct);
    }

    /// <summary>
    /// Ends the waiting deliveries of <paramref name="origin"/> in the company of the context (with a key that starts with
    /// <paramref name="keyPrefix"/>, or all): failed with <paramref name="reason"/>, envelope and secret emptied. Also the sender's way for the
    /// deliveries of a module that is off.
    /// </summary>
    internal static Task<int> EndAsync(KernelDbContext db, string origin, string? keyPrefix, string reason, DateTime now, CancellationToken ct)
    {
        var why = reason.Length > WebhookDelivery.ErrorLength ? reason[..WebhookDelivery.ErrorLength] : reason;
        var rows = db.Set<WebhookDelivery>().Where(d => d.State == DeliveryState.Pending && d.SubscriptionId == null && d.Origin == origin);
        if (keyPrefix is not null)
        {
            rows = rows.Where(d => d.IdempotencyKey != null && d.IdempotencyKey.StartsWith(keyPrefix));
        }

        // the state of the transport: no revision, no audit, no change log
        return rows.ExecuteUpdateAsync(
            s => s.SetProperty(d => d.State, DeliveryState.Failed)
                .SetProperty(d => d.NextAttemptDate, (DateTime?)null)
                .SetProperty(d => d.LastError, why)
                .SetProperty(d => d.Payload, "{}")
                .SetProperty(d => d.SecretProtected, (string?)null)
                .SetProperty(d => d.UpdateDate, now),
            ct);
    }
}
