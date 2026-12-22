using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Files;

/// <summary>
/// A file of a company, table <c>kernel.StoredFile</c>: what is known about bytes that lie in a <see cref="IFileStore"/> under
/// <see cref="StorageKey"/>. A deleted row keeps its file (retention); only an upload whose row could not be saved is removed from the store.
/// </summary>
internal sealed class StoredFile : CompanyEntity
{
    public const int FileNameLength = 255;

    public const int ContentTypeLength = 100;

    public const int StorageKeyLength = 200;

    public const int PurposeLength = 40;

    public const int CreatedByLength = 200;

    /// <summary>The cleaned name (<c>FileNames.Clean</c>).</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>From the bytes (<c>FileTypes.Detect</c>), never from a browser.</summary>
    public string ContentType { get; set; } = string.Empty;

    public long Size { get; set; }

    /// <summary>The SHA-256 of the content, lower case hex.</summary>
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Where the bytes are: <c>local:{companyId}/{yyyy}/{guid:N}</c>; the part before the colon names the store. Never leaves the server.</summary>
    [NoAudit]
    public string StorageKey { get; set; } = string.Empty;

    /// <summary>What the file is for: <c>attachment</c>, later <c>image</c>, <c>document-pdf</c> …</summary>
    public string Purpose { get; set; } = string.Empty;

    /// <summary>The name of the one who stored it, as it was then; null for the system.</summary>
    public string? CreatedByName { get; set; }
}

/// <summary>
/// That a file hangs on a record of any module, table <c>kernel.Attachment</c>: the record by its kind and its <c>AppId</c>, without a foreign key
/// into the module's schema. Its changes show in the history of that record.
/// </summary>
internal sealed class Attachment : CompanyEntity, IAuditChild
{
    public const int NoteLength = 300;

    /// <summary>The kind of the record (<c>contacts.contact</c>).</summary>
    public string RecordType { get; set; } = string.Empty;

    /// <summary>The <c>AppId</c> of the record.</summary>
    public Guid RecordId { get; set; }

    public long StoredFileId { get; set; }

    public StoredFile StoredFile { get; set; } = null!;

    public string? Note { get; set; }

    public int SortOrder { get; set; }

    public RecordRef AuditRoot => new(RecordType, RecordId);
}

internal sealed class StoredFileConfiguration : IEntityTypeConfiguration<StoredFile>
{
    public void Configure(EntityTypeBuilder<StoredFile> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.Sha256 });
        builder.HasIndex(x => x.StorageKey).IsUnique();
        builder.Property(x => x.FileName).HasMaxLength(StoredFile.FileNameLength);
        builder.Property(x => x.ContentType).HasMaxLength(StoredFile.ContentTypeLength);
        builder.Property(x => x.Sha256).HasMaxLength(64);
        builder.Property(x => x.StorageKey).HasMaxLength(StoredFile.StorageKeyLength);
        builder.Property(x => x.Purpose).HasMaxLength(StoredFile.PurposeLength);
        builder.Property(x => x.CreatedByName).HasMaxLength(StoredFile.CreatedByLength);
    }
}

internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.RecordType, x.RecordId });
        builder.Property(x => x.RecordType).HasMaxLength(AuditLog.TypeLength);
        builder.Property(x => x.Note).HasMaxLength(Attachment.NoteLength);
        builder.HasOne(x => x.StoredFile).WithMany().HasForeignKey(x => x.StoredFileId).OnDelete(DeleteBehavior.Restrict);
    }
}
