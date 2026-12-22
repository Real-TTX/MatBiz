using MatBiz.Documents.Models;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Documents.Data;

/// <summary>The database of the module "Dokumente", schema <c>documents</c>, owned by this module alone.</summary>
internal sealed class DocumentsDbContext(DbContextOptions<DocumentsDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "documents";

    public override string Schema => SchemaName;

    public DbSet<Document> Document => Set<Document>();

    public DbSet<DocumentVersion> DocumentVersion => Set<DocumentVersion>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Document>(e =>
        {
            e.HasCustomValues(filterable: true);
            e.HasIndex(x => new { x.CompanyId, x.Title });
            e.HasIndex(x => x.Tags).HasMethod("gin");
            e.Property(x => x.Title).HasMaxLength(Models.Document.TitleLength);
            e.Property(x => x.KindKey).HasMaxLength(Models.Document.KindLength);
            e.Property(x => x.Description).HasMaxLength(Models.Document.DescriptionLength);
            e.Property(x => x.FileName).HasMaxLength(Models.Document.FileNameLength);
            e.Property(x => x.ContentType).HasMaxLength(Models.Document.ContentTypeLength);
        });
        modelBuilder.Entity<DocumentVersion>(e =>
        {
            e.HasIndex(x => new { x.DocumentId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.CompanyId, x.Sha256 });
            e.Property(x => x.FileName).HasMaxLength(Models.Document.FileNameLength);
            e.Property(x => x.ContentType).HasMaxLength(Models.Document.ContentTypeLength);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.Comment).HasMaxLength(Models.DocumentVersion.CommentLength);
            e.Property(x => x.CreatedByName).HasMaxLength(Models.DocumentVersion.CreatedByLength);
            e.HasOne(x => x.Document).WithMany(x => x.Versions).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Documents --startup-project
/// src/Modules/MatBiz.Documents --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class DocumentsDesignTimeFactory : BizDesignTimeFactory<DocumentsDbContext>;
