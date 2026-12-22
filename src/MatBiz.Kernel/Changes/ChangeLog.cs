using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Changes;

/// <summary>
/// A line of <c>kernel.ChangeLog</c>: the one row every change of a record leaves, the stream clients sync from (<c>GET changes</c>, K-16).
/// Only inserted (by <c>BizDbContext</c> with raw SQL, in the transaction of the change), never changed.
/// </summary>
internal sealed class ChangeLog
{
    /// <summary>The position in the log (identity): the cursor of a reader.</summary>
    public long Seq { get; set; }

    /// <summary>The transaction that wrote the line (<c>xid8</c>, <c>pg_current_xact_id()</c>): a reader only reads finished transactions.</summary>
    public ulong Txid { get; set; }

    /// <summary>The company of the record; null for a record without one.</summary>
    public long? CompanyId { get; set; }

    /// <summary>The kind of record (<c>sample.note</c>).</summary>
    public string RecordType { get; set; } = string.Empty;

    /// <summary>The id of the record outside the database.</summary>
    public Guid AppId { get; set; }

    /// <summary>The revision of the record after the change.</summary>
    public long Revision { get; set; }

    /// <summary><c>created</c>, <c>updated</c> or <c>deleted</c>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>When it changed (UTC).</summary>
    public DateTime ChangedAt { get; set; }

    /// <summary>The person who changed it; null for the system.</summary>
    public long? PersonId { get; set; }
}

/// <summary>The table of the change log in the kernel's schema.</summary>
internal sealed class ChangeLogConfiguration : IEntityTypeConfiguration<ChangeLog>
{
    public void Configure(EntityTypeBuilder<ChangeLog> builder)
    {
        builder.HasKey(x => x.Seq);
        builder.Property(x => x.Seq).UseIdentityAlwaysColumn();
        builder.Property(x => x.Txid).HasColumnType("xid8").HasDefaultValueSql("pg_current_xact_id()").ValueGeneratedOnAdd();
        builder.Property(x => x.RecordType).HasMaxLength(100);
        builder.Property(x => x.Kind).HasMaxLength(10);

        // the reader goes through one company in the order of the transactions (see ChangeLogReader)
        builder.HasIndex(x => new { x.CompanyId, x.Txid, x.Seq });
    }
}
