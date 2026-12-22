using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// The stationery of a company, table <c>kernel.Stationery</c> (V-07): one row per company, created when it first saves. A column that is
/// null has not been chosen: the default holds (<c>classic</c>, <c>classic</c>, <c>medium</c>, the accent of <see cref="StationeryDefaults"/>, the footer from the master
/// data), and an industry (<see cref="StationeryEditionStep"/>) may set it.
/// </summary>
internal sealed class Stationery : CompanyEntity
{
    public const int KeyLength = 20;

    public const int SignatureLength = 60;

    public const int FooterColumnLength = 1000;

    /// <summary>The most lines of a column of the footer that say something.</summary>
    public const int FooterLines = 12;

    public string? Design { get; set; }

    public string? Layout { get; set; }

    public string? LogoSize { get; set; }

    public string? AccentColor { get; set; }

    public string? Signature { get; set; }

    /// <summary>The columns of the footer written by hand (a JSON array of at most four texts); null: made from the master data.</summary>
    public string? FooterColumns { get; set; }
}

/// <summary>
/// A file stored with an issued document, table <c>kernel.DocumentArtifact</c>: the PDF and the print model (V-07), later the XML (V-08). Written
/// in the transaction of the issue, never changed or deleted (<see cref="IAppendOnly"/>), never synced to clients.
/// </summary>
internal sealed class DocumentArtifact : CompanyEntity, IAppendOnly, INotInChangeLog
{
    public const int ProfileLength = 40;

    public const int FileNameLength = 200;

    public Guid DocumentAppId { get; set; }

    public DocumentArtifactKind Kind { get; set; }

    /// <summary>Empty for the PDF and the print model; the profile of an e-invoice (V-08).</summary>
    public string Profile { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    [NoAudit]
    public byte[] Content { get; set; } = [];

    public long Length { get; set; }

    /// <summary>The SHA-256 of <see cref="Content"/>, lower case hex.</summary>
    public string Sha256 { get; set; } = string.Empty;
}

/// <summary>
/// A picture the print model of an issued document refers to, table <c>kernel.PrintAsset</c>: the logo as it was at the issue, once per content
/// and company. Never changed (another logo is another row).
/// </summary>
internal sealed class PrintAsset : CompanyEntity, INotInChangeLog, INotAudited
{
    public string Sha256 { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public byte[] Content { get; set; } = [];
}

internal sealed class StationeryConfiguration : IEntityTypeConfiguration<Stationery>
{
    public void Configure(EntityTypeBuilder<Stationery> builder)
    {
        builder.HasIndex(x => x.CompanyId).IsUnique();
        builder.Property(x => x.Design).HasMaxLength(Stationery.KeyLength);
        builder.Property(x => x.Layout).HasMaxLength(Stationery.KeyLength);
        builder.Property(x => x.LogoSize).HasMaxLength(Stationery.KeyLength);
        builder.Property(x => x.AccentColor).HasMaxLength(7);
        builder.Property(x => x.Signature).HasMaxLength(Stationery.SignatureLength);
        builder.Property(x => x.FooterColumns).HasColumnType("jsonb");
    }
}

internal sealed class DocumentArtifactConfiguration : IEntityTypeConfiguration<DocumentArtifact>
{
    public void Configure(EntityTypeBuilder<DocumentArtifact> builder)
    {
        builder.HasIndex(x => new { x.DocumentAppId, x.Kind, x.Profile }).IsUnique();
        builder.Property(x => x.Profile).HasMaxLength(DocumentArtifact.ProfileLength);
        builder.Property(x => x.FileName).HasMaxLength(DocumentArtifact.FileNameLength);
        builder.Property(x => x.ContentType).HasMaxLength(100);
        builder.Property(x => x.Content).HasColumnType("bytea");
        builder.Property(x => x.Sha256).HasMaxLength(64);
    }
}

internal sealed class PrintAssetConfiguration : IEntityTypeConfiguration<PrintAsset>
{
    public void Configure(EntityTypeBuilder<PrintAsset> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.Sha256 }).IsUnique();
        builder.Property(x => x.Sha256).HasMaxLength(64);
        builder.Property(x => x.ContentType).HasMaxLength(40);
        builder.Property(x => x.Content).HasColumnType("bytea");
    }
}
