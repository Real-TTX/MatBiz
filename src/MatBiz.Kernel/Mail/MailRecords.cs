using MatBiz.Contracts.Mail;
using MatBiz.Domain.Mail;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// One mail of a company, table <c>kernel.MailDelivery</c>: queued, tried until it went out or failed three times, the log of the pages. It
/// keeps the names and the size of its attachments, never their content (<see cref="MailContent"/> holds the finished message until it is sent).
/// A state of the transport, so no audit and no change log.
/// </summary>
internal sealed class MailDelivery : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public const int KeyLength = 200;

    public const int RecordTypeLength = 100;

    public long CompanyId { get; set; }

    public string? TemplateKey { get; set; }

    public string? RecordType { get; set; }

    public Guid? RecordId { get; set; }

    /// <summary>The recipients, separated by comma.</summary>
    public string To { get; set; } = string.Empty;

    public string? Cc { get; set; }

    public string? Bcc { get; set; }

    public string Subject { get; set; } = string.Empty;

    public MailWay Way { get; set; }

    public MailDeliveryState State { get; set; } = MailDeliveryState.Pending;

    public int Attempts { get; set; }

    public DateTime? NextAttemptAt { get; set; }

    public DateTime? LastAttemptAt { get; set; }

    public DateTime? SentAt { get; set; }

    public string? Error { get; set; }

    public string? DedupKey { get; set; }

    /// <summary>
    /// The correlation of the call that queued it (E-14): the events of its sending (<c>kernel.mail.sent</c>, <c>.failed</c>) carry it, so the
    /// work in the background stays tied to its cause (a rule does not start itself through its own mail).
    /// </summary>
    public string? CorrelationId { get; set; }

    /// <summary>The names of the attachments, one per line.</summary>
    public string AttachmentNames { get; set; } = string.Empty;

    /// <summary>The size of the finished message in bytes.</summary>
    public long Size { get; set; }
}

/// <summary>
/// The finished message of a <see cref="MailDelivery"/> (MIME, attachments included), table <c>kernel.MailContent</c>: a new attempt needs it.
/// Removed once the mail went out, else 30 days after its last attempt. No audit, no change log.
/// </summary>
internal sealed class MailContent : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public long CompanyId { get; set; }

    public long MailDeliveryId { get; set; }

    /// <summary>The mail it belongs to (set when both are added in one save).</summary>
    public MailDelivery? Delivery { get; set; }

    /// <summary>The message as it goes to the server.</summary>
    [NoAudit]
    public byte[] Mime { get; set; } = [];
}

/// <summary>
/// The text a company gave a template in one language, table <c>kernel.MailTemplate</c>: there are rows only for what was changed; "back
/// to the default" deletes the row.
/// </summary>
internal sealed class MailTemplate : CompanyEntity
{
    public const int KeyLength = 100;

    public const int BodyLength = 20_000;

    public string Key { get; set; } = string.Empty;

    public string Language { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;
}

internal sealed class MailDeliveryConfiguration : IEntityTypeConfiguration<MailDelivery>
{
    public void Configure(EntityTypeBuilder<MailDelivery> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.DedupKey }).IsUnique().HasFilter("\"DedupKey\" IS NOT NULL");
        builder.HasIndex(x => new { x.State, x.NextAttemptAt });
        builder.HasIndex(x => new { x.CompanyId, x.RecordType, x.RecordId });
        builder.Property(x => x.TemplateKey).HasMaxLength(MailTemplate.KeyLength);
        builder.Property(x => x.RecordType).HasMaxLength(MailDelivery.RecordTypeLength);
        builder.Property(x => x.Subject).HasMaxLength(MailLimits.SubjectLength);
        builder.Property(x => x.Way).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Error).HasMaxLength(MailErrors.Length);
        builder.Property(x => x.DedupKey).HasMaxLength(MailDelivery.KeyLength);
        builder.Property(x => x.CorrelationId).HasMaxLength(100);
    }
}

internal sealed class MailContentConfiguration : IEntityTypeConfiguration<MailContent>
{
    public void Configure(EntityTypeBuilder<MailContent> builder)
    {
        builder.HasIndex(x => x.MailDeliveryId).IsUnique();
        builder.HasOne(x => x.Delivery).WithMany().HasForeignKey(x => x.MailDeliveryId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class MailTemplateConfiguration : IEntityTypeConfiguration<MailTemplate>
{
    public void Configure(EntityTypeBuilder<MailTemplate> builder)
    {
        // only rows that are not deleted: "back to the default" and a new text later stay possible
        builder.HasIndex(x => new { x.CompanyId, x.Key, x.Language }).IsUnique().HasFilter("\"UpdateState\" <> 0");
        builder.Property(x => x.Key).HasMaxLength(MailTemplate.KeyLength);
        builder.Property(x => x.Language).HasMaxLength(8);
        builder.Property(x => x.Subject).HasMaxLength(MailLimits.SubjectLength);
        builder.Property(x => x.Body).HasMaxLength(MailTemplate.BodyLength);
    }
}
