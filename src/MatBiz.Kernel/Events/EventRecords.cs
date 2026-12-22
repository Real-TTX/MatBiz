using MatBiz.Contracts.Events;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Events;

/// <summary>
/// An address that gets the events of a company (all types or some), signed with its secret, table <c>kernel.WebhookSubscription</c>. The
/// secret is protected (<c>ISecretProtector</c>), never audited and shown only once. The fields of the last delivery are written by the sender
/// with a plain update (no revision, no audit, no change log): they are a state of the transport, not a change of the webhook.
/// </summary>
internal sealed class WebhookSubscription : CompanyEntity
{
    public const int NameLength = 100;

    public const int UrlLength = 2000;

    public string Name { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    /// <summary>The secret, protected with the key ring of the installation.</summary>
    [NoAudit]
    public string SecretProtected { get; set; } = string.Empty;

    /// <summary>The types it gets (<c>contacts.contact.created</c>); empty for every type.</summary>
    public List<string> EventTypes { get; set; } = [];

    public bool IsActive { get; set; } = true;

    [NoAudit]
    public DateTime? LastDeliveryDate { get; set; }

    [NoAudit]
    public int? LastStatusCode { get; set; }

    [NoAudit]
    public int FailedInRow { get; set; }

    /// <summary>Whether it gets events of <paramref name="eventType"/>.</summary>
    public bool Wants(string eventType) => EventTypes.Count == 0 || EventTypes.Contains(eventType, StringComparer.Ordinal);
}

/// <summary>
/// One event for one webhook, table <c>kernel.WebhookDelivery</c>: tried until it is delivered or the attempts are used up. Either for a
/// <see cref="WebhookSubscription"/> of the company, or for a target of its own that a module queued through <see cref="IWebhookQueue"/>
/// (address, secret and <c>Idempotency-Key</c> on the row; E-14's rules).
/// </summary>
internal sealed class WebhookDelivery : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public const int TypeLength = 200;

    public const int ErrorLength = 2000;

    public const int KeyLength = 200;

    public const int OriginLength = 64;

    public long CompanyId { get; set; }

    /// <summary>The webhook of the company; null for a target of a module's own (<see cref="Url"/>).</summary>
    public long? SubscriptionId { get; set; }

    /// <summary>The address of a module's own target; null for a webhook of the company.</summary>
    public string? Url { get; set; }

    /// <summary>The secret of a module's own target, protected with the key ring of the installation.</summary>
    [NoAudit]
    public string? SecretProtected { get; set; }

    /// <summary>The key a receiver recognises a repeat by (the header <c>Idempotency-Key</c>); unique in the company.</summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>The module that queued a target of its own (<c>automation</c>); null for a webhook of the company.</summary>
    public string? Origin { get; set; }

    public Guid EventId { get; set; }

    public string EventType { get; set; } = string.Empty;

    /// <summary>The envelope as it is sent (<c>EventEnvelope.ToJson</c>), a <c>jsonb</c> column; the body of the POST is this text as read back, and it is what is signed.</summary>
    public string Payload { get; set; } = "{}";

    public DeliveryState State { get; set; } = DeliveryState.Pending;

    public int Attempts { get; set; }

    public DateTime? NextAttemptDate { get; set; }

    public DateTime? DeliveredDate { get; set; }

    public int? LastStatusCode { get; set; }

    public string? LastError { get; set; }
}

/// <summary>
/// That one handler got one event, table <c>kernel.EventReceipt</c>: a retry runs only the handlers without one. The handler's own save and
/// this row are no transaction, so a handler stays idempotent.
/// </summary>
internal sealed class EventReceipt : BizEntity, INotAudited, INotInChangeLog
{
    public const int HandlerLength = 200;

    public Guid EventId { get; set; }

    /// <summary>The module and the full name of the handler's type (<c>stock/MatBiz.Stock.Business.OrderHandler</c>).</summary>
    public string Handler { get; set; } = string.Empty;

    public DateTime HandledDate { get; set; }
}

internal sealed class WebhookSubscriptionConfiguration : IEntityTypeConfiguration<WebhookSubscription>
{
    public void Configure(EntityTypeBuilder<WebhookSubscription> builder)
    {
        builder.Property(x => x.Name).HasMaxLength(WebhookSubscription.NameLength);
        builder.Property(x => x.Url).HasMaxLength(WebhookSubscription.UrlLength);
        builder.Property(x => x.SecretProtected).HasMaxLength(1000);
        builder.Property(x => x.EventTypes).HasColumnType("text[]");
    }
}

internal sealed class WebhookDeliveryConfiguration : IEntityTypeConfiguration<WebhookDelivery>
{
    public void Configure(EntityTypeBuilder<WebhookDelivery> builder)
    {
        builder.HasIndex(x => new { x.SubscriptionId, x.EventId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");
        builder.HasIndex(x => new { x.State, x.NextAttemptDate });
        builder.Property(x => x.EventType).HasMaxLength(WebhookDelivery.TypeLength);
        builder.Property(x => x.Url).HasMaxLength(WebhookSubscription.UrlLength);
        builder.Property(x => x.SecretProtected).HasMaxLength(1000);
        builder.Property(x => x.IdempotencyKey).HasMaxLength(WebhookDelivery.KeyLength);
        builder.Property(x => x.Origin).HasMaxLength(WebhookDelivery.OriginLength);
        builder.Property(x => x.Payload).HasColumnType("jsonb");
        builder.Property(x => x.LastError).HasMaxLength(WebhookDelivery.ErrorLength);
        builder.HasOne<WebhookSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EventReceiptConfiguration : IEntityTypeConfiguration<EventReceipt>
{
    public void Configure(EntityTypeBuilder<EventReceipt> builder)
    {
        builder.HasIndex(x => new { x.EventId, x.Handler }).IsUnique();
        builder.HasIndex(x => x.HandledDate);
        builder.Property(x => x.Handler).HasMaxLength(EventReceipt.HandlerLength);
    }
}
