using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Documents.Data;

public enum DocumentKind
{
    Contract,
    Offer,
    Invoice,
    Certificate,
    Correspondence,
    Image,
    Other,
}

/// <summary>A document of a tenant: what it is (title, kind, tags) and its current file; every upload of a new file is a version of its own.</summary>
public class Document : TenantEntity
{
    public string Title { get; set; } = "";

    public DocumentKind Kind { get; set; } = DocumentKind.Other;

    public string? Description { get; set; }

    public List<string> Tags { get; set; } = [];

    public string? CustomValues { get; set; }

    /// <summary>The number of the current version (1, 2, …).</summary>
    public int CurrentVersion { get; set; }

    /// <summary>The file name of the current version (for lists and search).</summary>
    public string FileName { get; set; } = "";

    public string ContentType { get; set; } = "application/octet-stream";

    public long Size { get; set; }

    public List<DocumentVersion> Versions { get; set; } = [];
}

/// <summary>One file of a document. The file itself lies in the data folder of the module under <see cref="StorageKey"/>, never under a name a person chose.</summary>
public class DocumentVersion : TenantEntity
{
    public long DocumentId { get; set; }

    public Document? Document { get; set; }

    public int Number { get; set; }

    public string FileName { get; set; } = "";

    public string ContentType { get; set; } = "application/octet-stream";

    public long Size { get; set; }

    /// <summary>SHA-256 of the content (hex): proves the file is unchanged and finds an upload of the same file again.</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>The place in the store: <c>{tenant}/{yyyy}/{guid}</c>.</summary>
    public string StorageKey { get; set; } = "";

    public string? Comment { get; set; }
}

/// <summary>The database of the document module: the schema <c>documents</c>, owned by this module alone.</summary>
public class DocumentsDbContext(DbContextOptions<DocumentsDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "documents";

    public override string Schema => SchemaName;

    protected override string Source => DocumentsModule.ModuleId;

    public DbSet<Document> Document => Set<Document>();

    public DbSet<DocumentVersion> DocumentVersion => Set<DocumentVersion>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Document>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.Title });
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(150);
        });
        b.Entity<DocumentVersion>(e =>
        {
            e.HasIndex(x => new { x.DocumentId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.Sha256 });
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(150);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.StorageKey).HasMaxLength(200);
            e.HasOne(x => x.Document).WithMany(x => x.Versions).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class DocumentsDesignFactory() : ModuleDesignTimeFactory<DocumentsDbContext>(DocumentsDbContext.SchemaName);
