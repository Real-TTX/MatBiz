using MatBiz.Kernel.Data;
using MatBiz.Reports.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Reports.Data;

/// <summary>The database of the module <c>reports</c>, schema <c>reports</c>: the single values, whether all of them are there, and the stored views.</summary>
internal sealed class ReportsDbContext(DbContextOptions<ReportsDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "reports";

    public override string Schema => SchemaName;

    public DbSet<Fact> Fact => Set<Fact>();

    public DbSet<ReadMark> ReadMark => Set<ReadMark>();

    public DbSet<View> View => Set<View>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Fact>(e =>
        {
            // a part of a step of a document is there once, whoever writes it: an event, the same event again, or reading everything anew
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.DocumentAppId, x.Step, x.Part }).IsUnique();

            // the sums of a period; what they need stands in the index, so a sum need not read the table
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.FactDate }).IncludeProperties(x => new { x.Amount, x.Currency, x.Documents, x.Stands, x.ComparedFrom });

            // the newest name of a customer and of an item
            e.HasIndex(x => new { x.CompanyId, x.ContactAppId, x.FactDate });
            e.HasIndex(x => new { x.CompanyId, x.ItemAppId, x.FactDate });
            e.Property(x => x.DocumentType).HasMaxLength(Models.Fact.TypeLength);
            e.Property(x => x.Reference).HasMaxLength(Models.Fact.NameLength);
            e.Property(x => x.ContactName).HasMaxLength(Models.Fact.NameLength);
            e.Property(x => x.ItemNumber).HasMaxLength(Models.Fact.NumberLength);
            e.Property(x => x.ItemName).HasMaxLength(Models.Fact.NameLength);
            e.Property(x => x.Quantity).HasColumnType("numeric(14,3)");
            e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.TaxCase).HasMaxLength(Models.Fact.TaxCaseLength);
            e.Property(x => x.TaxPercent).HasColumnType("numeric(5,2)");
        });
        modelBuilder.Entity<ReadMark>(e => e.HasIndex(x => x.CompanyId).IsUnique());
        modelBuilder.Entity<View>(e =>
        {
            // two groups of names that know nothing of each other: what one keeps for oneself, and what the company shares
            e.HasIndex(x => new { x.CompanyId, x.OwnerAccountId, x.Name }).IsUnique().HasFilter("NOT \"Shared\" AND \"UpdateState\" <> 0");
            e.HasIndex(x => new { x.CompanyId, x.Name }, "IX_View_Shared").IsUnique().HasFilter("\"Shared\" AND \"UpdateState\" <> 0");
            e.Property(x => x.Name).HasMaxLength(Models.View.NameLength);
            e.Property(x => x.Definition).HasColumnType("jsonb");
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Reports --startup-project src/Modules/MatBiz.Reports
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class ReportsDesignTimeFactory : BizDesignTimeFactory<ReportsDbContext>;
