using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Transfer;

/// <summary>
/// One import of a file into one target, table <c>kernel.ImportJob</c> (K-21): the file until it is imported (<see cref="StorageKey"/>), its headers,
/// the mapping of the columns, the counts and the state. In the audit log, not in the change log (clients do not sync it).
/// </summary>
internal sealed class ImportJob : CompanyEntity, INotInChangeLog
{
    public const int TargetLength = 100;

    public const int FileNameLength = 255;

    public const int StorageKeyLength = 200;

    /// <summary>The target (<c>sample.notes</c>).</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>The name of the file, cleaned (no folders).</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Where the file lies below <c>{data}/tmp/import</c> until the import (<see cref="TransferStore"/>); null after it.</summary>
    [NoAudit]
    public string? StorageKey { get; set; }

    public ImportJobStatus Status { get; set; } = ImportJobStatus.Uploaded;

    /// <summary>The headers of the file as a JSON array, <c>jsonb</c>.</summary>
    [NoAudit]
    public string Headers { get; set; } = "[]";

    /// <summary>The column of each field as a JSON object (<c>{"title": 0}</c>), <c>jsonb</c>.</summary>
    public string Mapping { get; set; } = "{}";

    public int Rows { get; set; }

    public int Valid { get; set; }

    public int Invalid { get; set; }

    public int Imported { get; set; }

    public int Failed { get; set; }

    /// <summary>When the import ended (UTC); null before.</summary>
    public DateTime? CompletedAt { get; set; }
}

/// <summary>
/// What is wrong with one row of an import, table <c>kernel.ImportJobError</c>: the errors of a test run replace those of the one before, those of
/// the import replace those of the test. At most <see cref="TransferService.MaxErrors"/> per run. No audit, no change log.
/// </summary>
internal sealed class ImportJobError : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int FieldLength = 100;

    public const int MessageLength = 500;

    public long ImportJobId { get; set; }

    /// <summary>The line of the file the row starts on (the header is line 1).</summary>
    public int Line { get; set; }

    /// <summary>The name of the field; null for the whole row.</summary>
    public string? Field { get; set; }

    /// <summary>The text, in the language of the person who ran the test or the import.</summary>
    public string Message { get; set; } = string.Empty;
}

internal sealed class ImportJobConfiguration : IEntityTypeConfiguration<ImportJob>
{
    public void Configure(EntityTypeBuilder<ImportJob> builder)
    {
        builder.Property(x => x.Target).HasMaxLength(ImportJob.TargetLength);
        builder.Property(x => x.FileName).HasMaxLength(ImportJob.FileNameLength);
        builder.Property(x => x.StorageKey).HasMaxLength(ImportJob.StorageKeyLength);
        builder.Property(x => x.Headers).HasColumnType("jsonb");
        builder.Property(x => x.Mapping).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.CompanyId, x.CreateDate });
    }
}

internal sealed class ImportJobErrorConfiguration : IEntityTypeConfiguration<ImportJobError>
{
    public void Configure(EntityTypeBuilder<ImportJobError> builder)
    {
        builder.Property(x => x.Field).HasMaxLength(ImportJobError.FieldLength);
        builder.Property(x => x.Message).HasMaxLength(ImportJobError.MessageLength);
        builder.HasOne<ImportJob>().WithMany().HasForeignKey(x => x.ImportJobId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.ImportJobId, x.Line });
    }
}
