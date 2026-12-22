using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Audit;

/// <summary>
/// A line of <c>kernel.AuditLog</c>: who did what to which record, when, in which company. A log, so the exception to ARCHITECTURE 5.1: no
/// <c>AppId</c>, no <c>Revision</c>, no <c>UpdateState</c>, no change log and no audit of itself. Only inserted (with raw SQL, by the
/// <see cref="IAuditSink"/> in the transaction of the change, or by <see cref="IAuditLog"/>), never changed or deleted (<see cref="IAppendOnly"/>).
/// </summary>
internal sealed class AuditLog : IAppendOnly
{
    public const int ActorNameLength = 200;

    public const int SourceLength = 64;

    public const int ActionLength = 64;

    public const int TypeLength = 100;

    public const int SummaryLength = 1000;

    public const int CorrelationLength = 100;

    /// <summary>The position in the log (identity).</summary>
    public long Id { get; set; }

    /// <summary>When it happened (UTC).</summary>
    public DateTime OccurredDate { get; set; }

    /// <summary>The company; null for an entry of the whole installation (a sign-in).</summary>
    public long? CompanyId { get; set; }

    /// <summary>The person or device; null for the system and for nobody.</summary>
    public long? ActorId { get; set; }

    /// <summary>The name of the actor as it was then.</summary>
    public string? ActorName { get; set; }

    /// <summary>The module (its schema without prefix) or <c>kernel</c>.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary><c>created</c>, <c>updated</c>, <c>deleted</c> or a name like <c>issued</c>, <c>signin</c>, <c>export</c>.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>The kind of the record (<c>sample.note</c>); null for an entry about no record.</summary>
    public string? RecordType { get; set; }

    /// <summary>The <c>AppId</c> of the record.</summary>
    public Guid? RecordId { get; set; }

    /// <summary>The kind of the main record (equal to <see cref="RecordType"/> when it has none).</summary>
    public string? RootType { get; set; }

    /// <summary>The <c>AppId</c> of the main record.</summary>
    public Guid? RootId { get; set; }

    /// <summary>A sentence for people (at most 1000 characters).</summary>
    public string? Summary { get; set; }

    /// <summary>The changed fields as JSON: <c>[{"field": …, "old": …, "new": …}]</c>; null when there are none.</summary>
    public string? Changes { get; set; }

    /// <summary>The correlation id of the call (<c>BizActor.CorrelationId</c>).</summary>
    public string? CorrelationId { get; set; }
}

/// <summary>The table of the audit log in the kernel's schema.</summary>
internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityAlwaysColumn();
        builder.Property(x => x.ActorName).HasMaxLength(AuditLog.ActorNameLength);
        builder.Property(x => x.Source).HasMaxLength(AuditLog.SourceLength);
        builder.Property(x => x.Action).HasMaxLength(AuditLog.ActionLength);
        builder.Property(x => x.RecordType).HasMaxLength(AuditLog.TypeLength);
        builder.Property(x => x.RootType).HasMaxLength(AuditLog.TypeLength);
        builder.Property(x => x.Summary).HasMaxLength(AuditLog.SummaryLength);
        builder.Property(x => x.Changes).HasColumnType("jsonb");
        builder.Property(x => x.CorrelationId).HasMaxLength(AuditLog.CorrelationLength);

        // the history of a record (newest first), the log of a company by time, and one call
        builder.HasIndex(x => new { x.CompanyId, x.RootType, x.RootId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.OccurredDate });
        builder.HasIndex(x => x.CorrelationId);
    }
}
