using MatBiz.Contracts.Archive;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Archive;

/// <summary>
/// A file of an issued document on its way to MatPaper, table <c>kernel.ArchiveJob</c> (C-07). The row is what keeps a document from being filed twice: one per company,
/// document and file. It is a log of its own, so the audit log does not repeat it.
/// </summary>
internal sealed class ArchiveJob : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int ErrorLength = 100;

    public Guid DocumentId { get; set; }

    public string DocumentType { get; set; } = string.Empty;

    public string? Number { get; set; }

    public ArchiveArtifact Artifact { get; set; }

    public ArchiveJobStatus Status { get; set; }

    public int Attempts { get; set; }

    public DateTime? NextAttempt { get; set; }

    /// <summary>Until when the one who sends it has it alone; a worker that died gives it back this way.</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>The address of the MatPaper that got it (or was asked last): the numbers belong to it.</summary>
    public string? Server { get; set; }

    public long? RemoteId { get; set; }

    public string? RemoteStatus { get; set; }

    /// <summary>The hash of the file, noted before it is sent: what comes back from MatPaper with it is ours.</summary>
    public string? ContentHash { get; set; }

    /// <summary>The text key of what went wrong last.</summary>
    public string? Error { get; set; }

    /// <summary>MatPaper's words for it, cleaned.</summary>
    public string? ErrorDetail { get; set; }
}

/// <summary>A receipt fetched from MatPaper, table <c>kernel.PaperReceipt</c> (C-07). Never deleted: what is not marked over there any more is <see cref="PaperReceiptStatus.Gone"/>.</summary>
internal sealed class PaperReceipt : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int TitleLength = 300;

    public const int NameLength = 200;

    /// <summary>The address of the MatPaper it comes from: a number says nothing without it.</summary>
    public string Server { get; set; } = string.Empty;

    public long RemoteId { get; set; }

    public DateTime RemoteModified { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Correspondent { get; set; }

    public DateOnly? DocumentDate { get; set; }

    /// <summary>What is to be paid, from <see cref="Facts"/>: for sorting.</summary>
    public decimal? Gross { get; set; }

    /// <summary>The file in MatBiz (<c>StoredFile.AppId</c>).</summary>
    public Guid FileId { get; set; }

    public string FileName { get; set; } = string.Empty;

    /// <summary>The hash MatPaper names: of the XML for an XRechnung.</summary>
    public string? ContentHash { get; set; }

    /// <summary>The <see cref="ReceiptFactsDto"/> as JSON.</summary>
    public string Facts { get; set; } = "{}";

    public PaperReceiptStatus Status { get; set; }

    /// <summary>What it was before it was <see cref="PaperReceiptStatus.Gone"/>: marked again it is that once more.</summary>
    public PaperReceiptStatus? StatusBefore { get; set; }

    public string? TakenType { get; set; }

    public Guid? TakenId { get; set; }
}

internal sealed class ArchiveJobConfiguration : IEntityTypeConfiguration<ArchiveJob>
{
    public void Configure(EntityTypeBuilder<ArchiveJob> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.DocumentId, x.Artifact }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.NextAttempt });
        builder.Property(x => x.DocumentType).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.Number).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.Artifact).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Server).HasMaxLength(AiSettings.MaxAddress);
        builder.Property(x => x.RemoteStatus).HasMaxLength(20);
        builder.Property(x => x.ContentHash).HasMaxLength(64);
        builder.Property(x => x.Error).HasMaxLength(ArchiveJob.ErrorLength);
        builder.Property(x => x.ErrorDetail).HasMaxLength(PaperWords.MaxSentence);
    }
}

internal sealed class PaperReceiptConfiguration : IEntityTypeConfiguration<PaperReceipt>
{
    public void Configure(EntityTypeBuilder<PaperReceipt> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.Server, x.RemoteId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Status });
        builder.Property(x => x.Server).HasMaxLength(AiSettings.MaxAddress);
        builder.Property(x => x.Title).HasMaxLength(PaperReceipt.TitleLength);
        builder.Property(x => x.Correspondent).HasMaxLength(PaperReceipt.NameLength);
        builder.Property(x => x.Gross).HasPrecision(18, 2);
        builder.Property(x => x.FileName).HasMaxLength(255);
        builder.Property(x => x.ContentHash).HasMaxLength(64);
        builder.Property(x => x.Facts).HasColumnType("jsonb");
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.StatusBefore).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.TakenType).HasMaxLength(Document.KeyLength);
    }
}
