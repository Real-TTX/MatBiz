using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Notifications;

/// <summary>
/// A message to one person in one company, table <c>kernel.Notification</c> (port of generation 2): what happened (a text key, shown in the
/// person's language) and the record it is about. One per person and event, which keeps the delivery idempotent. Only a hint: no audit, no
/// change log (a client asks <c>GET notifications</c>).
/// </summary>
internal sealed class Notification : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public const int BodyLength = 500;

    public const int EventTypeLength = 100;

    public const int TitleKeyLength = 200;

    public const int IconLength = 50;

    public long CompanyId { get; set; }

    /// <summary>Who it is for (the person's key).</summary>
    public long AccountId { get; set; }

    /// <summary>The event it came from: a second delivery tells nobody twice.</summary>
    public Guid EventId { get; set; }

    public string EventType { get; set; } = string.Empty;

    /// <summary>The module of the event (<c>kernel</c> for the kernel).</summary>
    public string Module { get; set; } = string.Empty;

    /// <summary><c>subscription</c> or <c>assigned</c>.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>The text key of the title (the description of the event in the catalogue).</summary>
    public string TitleKey { get; set; } = string.Empty;

    /// <summary>The second line: the name, title or number of the record.</summary>
    public string? Body { get; set; }

    public string? RecordType { get; set; }

    public Guid? RecordId { get; set; }

    public string Icon { get; set; } = "bell";

    public DateTime? ReadAt { get; set; }
}

/// <summary>A person wants to be told about one kind of event in one company, table <c>kernel.NotificationSubscription</c>. A preference: no audit, no change log.</summary>
internal sealed class NotificationSubscription : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public long CompanyId { get; set; }

    public long AccountId { get; set; }

    public string EventType { get; set; } = string.Empty;
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.HasIndex(x => new { x.AccountId, x.EventId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.AccountId, x.ReadAt });
        builder.Property(x => x.EventType).HasMaxLength(Notification.EventTypeLength);
        builder.Property(x => x.Module).HasMaxLength(64);
        builder.Property(x => x.Reason).HasMaxLength(30);
        builder.Property(x => x.TitleKey).HasMaxLength(Notification.TitleKeyLength);
        builder.Property(x => x.Body).HasMaxLength(Notification.BodyLength);
        builder.Property(x => x.RecordType).HasMaxLength(Notification.EventTypeLength);
        builder.Property(x => x.Icon).HasMaxLength(Notification.IconLength);
    }
}

internal sealed class NotificationSubscriptionConfiguration : IEntityTypeConfiguration<NotificationSubscription>
{
    public void Configure(EntityTypeBuilder<NotificationSubscription> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.AccountId, x.EventType }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.EventType });
        builder.Property(x => x.EventType).HasMaxLength(Notification.EventTypeLength);
    }
}
