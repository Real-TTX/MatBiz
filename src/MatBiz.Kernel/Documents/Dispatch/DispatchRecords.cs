using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Documents.Dispatch;

/// <summary>
/// A dispatch of a document, table <c>kernel.DocumentDispatch</c> (V-11): a mail that follows its delivery (<see cref="MailDeliveryAppId"/>), or a note that the
/// document went out another way. Never deleted. It is a log of its own, so the audit log does not repeat it.
/// </summary>
internal sealed class DocumentDispatch : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int NoteLength = 500;

    public Guid DocumentAppId { get; set; }

    public DispatchChannel Channel { get; set; }

    public DispatchState State { get; set; }

    public string? To { get; set; }

    public string? Cc { get; set; }

    public string? Subject { get; set; }

    public string? Note { get; set; }

    /// <summary>What went with it (<c>DispatchAttachmentDto</c>s as a JSON array): names and hashes, never the bytes.</summary>
    public string Attachments { get; set; } = "[]";

    public string? Error { get; set; }

    public int Attempts { get; set; }

    public bool IsAutomatic { get; set; }

    /// <summary>The mail in the log of the mail service (<c>MailDelivery.AppId</c>).</summary>
    public Guid? MailDeliveryAppId { get; set; }

    /// <summary>The share whose link was in the mail (<c>DocumentShare.AppId</c>).</summary>
    public Guid? ShareAppId { get; set; }

    public DateTime? SentAt { get; set; }
}

/// <summary>
/// A link to a document for somebody without an account, table <c>kernel.DocumentShare</c> (V-11, port of generation 2's <c>ShareLink</c>). Its making and its
/// revoking show in the history of the document, never the token, the password or who looked; clients do not sync it.
/// </summary>
internal sealed class DocumentShare : CompanyEntity, IAuditChild, INotInChangeLog
{
    public const int TitleLength = 200;

    public const int MessageLength = 2000;

    public const int NameLength = 200;

    /// <summary>The secret of the link: random, never derived from an id or the time.</summary>
    [NoAudit]
    public Guid Token { get; set; }

    [NoAudit]
    public Guid DocumentAppId { get; set; }

    public string? Title { get; set; }

    public string? Message { get; set; }

    public string? RecipientName { get; set; }

    public DateTime ExpiresDate { get; set; }

    [NoAudit]
    public string? PasswordHash { get; set; }

    public DateTime? RevokedDate { get; set; }

    [NoAudit]
    public int ViewCount { get; set; }

    [NoAudit]
    public DateTime? LastViewDate { get; set; }

    public RecordRef AuditRoot => new(DocumentRecord.Type, DocumentAppId);
}

internal sealed class DocumentDispatchConfiguration : IEntityTypeConfiguration<DocumentDispatch>
{
    public void Configure(EntityTypeBuilder<DocumentDispatch> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.DocumentAppId });
        builder.HasIndex(x => new { x.CompanyId, x.MailDeliveryAppId });
        builder.Property(x => x.Channel).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Subject).HasMaxLength(Domain.Mail.MailLimits.SubjectLength);
        builder.Property(x => x.Note).HasMaxLength(DocumentDispatch.NoteLength);
        builder.Property(x => x.Attachments).HasColumnType("jsonb");
        builder.Property(x => x.Error).HasMaxLength(MailErrors.Length);
    }
}

internal sealed class DocumentShareConfiguration : IEntityTypeConfiguration<DocumentShare>
{
    public void Configure(EntityTypeBuilder<DocumentShare> builder)
    {
        builder.HasIndex(x => x.Token).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.DocumentAppId });
        builder.Property(x => x.Title).HasMaxLength(DocumentShare.TitleLength);
        builder.Property(x => x.Message).HasMaxLength(DocumentShare.MessageLength);
        builder.Property(x => x.RecipientName).HasMaxLength(DocumentShare.NameLength);
        builder.Property(x => x.PasswordHash).HasMaxLength(200);
    }
}
