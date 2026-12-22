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
/// no redirects, pauses of 1, 5, 30 minutes, 2 and 12 hours) with the header <c>Idempotency-Key</c>.
/// </summary>
public interface IWebhookQueue
{
    /// <summary>
    /// Queues <paramref name="envelope"/> for <paramref name="target"/> in the actor's company; the same <paramref name="idempotencyKey"/> again
    /// queues nothing and answers the first delivery.
    /// </summary>
    /// <returns>The id of the delivery.</returns>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    Task<Guid> EnqueueAsync(WebhookTarget target, EventEnvelope envelope, string idempotencyKey, string origin, CancellationToken ct = default);

    /// <summary>The deliveries of <paramref name="ids"/> in the actor's company, by id (those that are gone are left out).</summary>
    Task<IReadOnlyDictionary<Guid, WebhookDeliveryDto>> FindAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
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
        if (await FindByKeyAsync(key, ct) is { } existing)
        {
            return existing;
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
            return await FindByKeyAsync(key, ct) ?? throw new InvalidOperationException("A webhook delivery with this key vanished.");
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

    private Task<Guid?> FindByKeyAsync(string key, CancellationToken ct) =>
        db.Set<WebhookDelivery>().AsNoTracking().Where(d => d.IdempotencyKey == key).Select(d => (Guid?)d.AppId).FirstOrDefaultAsync(ct);
}
