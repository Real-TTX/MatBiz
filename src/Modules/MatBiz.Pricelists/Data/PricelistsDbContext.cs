using MatBiz.Kernel.Data;
using MatBiz.Pricelists.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pricelists.Data;

/// <summary>The database of the module, schema <c>pricelists</c>: price lists with their prices and assignments, credit limits and storage bins.</summary>
internal sealed class PricelistsDbContext(DbContextOptions<PricelistsDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "pricelists";

    /// <summary>What a unique index over records that can be deleted looks at.</summary>
    private const string Kept = "\"UpdateState\" <> 0";

    public override string Schema => SchemaName;

    public DbSet<PriceList> PriceList => Set<PriceList>();

    public DbSet<PriceListLine> PriceListLine => Set<PriceListLine>();

    public DbSet<PriceListAssignment> PriceListAssignment => Set<PriceListAssignment>();

    public DbSet<CreditAccount> CreditAccount => Set<CreditAccount>();

    public DbSet<CreditException> CreditException => Set<CreditException>();

    public DbSet<Bin> Bin => Set<Bin>();

    public DbSet<ItemBin> ItemBin => Set<ItemBin>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PriceList>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique().HasFilter(Kept);
            e.Property(x => x.Code).HasMaxLength(Models.PriceList.CodeLength);
            e.Property(x => x.Name).HasMaxLength(Models.PriceList.NameLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.DiscountPercent).HasColumnType("numeric(5,2)");
            e.Property(x => x.Notes).HasMaxLength(Models.PriceList.NotesLength);
            e.ToTable(t => t.HasCheckConstraint("CK_PriceList_Period", "\"ValidTo\" IS NULL OR \"ValidFrom\" IS NULL OR \"ValidTo\" >= \"ValidFrom\""));
        });
        modelBuilder.Entity<PriceListLine>(e =>
        {
            e.HasIndex(x => new { x.PriceListId, x.ItemId, x.MinQuantity }).IsUnique().HasFilter(Kept);
            e.HasIndex(x => new { x.CompanyId, x.ItemId });
            e.Property(x => x.MinQuantity).HasColumnType("numeric(14,3)");
            e.Property(x => x.Price).HasColumnType("numeric(18,4)");
            e.HasOne(x => x.PriceList).WithMany(x => x.Lines).HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_PriceListLine_Values", "\"MinQuantity\" > 0 AND \"Price\" >= 0"));
        });
        modelBuilder.Entity<PriceListAssignment>(e =>
        {
            e.HasIndex(x => new { x.PriceListId, x.ContactId }).IsUnique().HasFilter(Kept + " AND \"ContactId\" IS NOT NULL");
            e.HasIndex(x => new { x.PriceListId, x.PriceGroup }).IsUnique().HasFilter(Kept + " AND \"PriceGroup\" IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.ContactId });
            e.HasIndex(x => new { x.CompanyId, x.PriceGroup });
            e.Property(x => x.PriceGroup).HasMaxLength(Models.PriceListAssignment.GroupLength);
            e.HasOne(x => x.PriceList).WithMany(x => x.Assignments).HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_PriceListAssignment_One", "(\"ContactId\" IS NULL) <> (\"PriceGroup\" IS NULL)"));
        });
        modelBuilder.Entity<CreditAccount>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ContactId }).IsUnique().HasFilter(Kept);
            e.Property(x => x.CreditLimit).HasColumnType("numeric(18,2)");
            e.Property(x => x.BlockReason).HasMaxLength(Models.CreditAccount.ReasonLength);
            e.Property(x => x.Notes).HasMaxLength(Models.CreditAccount.NotesLength);
        });
        modelBuilder.Entity<CreditException>(e =>
        {
            // a document is issued once, so its event comes once
            e.HasIndex(x => new { x.CompanyId, x.DocumentAppId }).IsUnique();
        });
        modelBuilder.Entity<Bin>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.LocationId, x.Code }).IsUnique().HasFilter(Kept);
            e.Property(x => x.Code).HasMaxLength(Models.Bin.CodeLength);
            e.Property(x => x.Name).HasMaxLength(Models.Bin.NameLength);
        });
        modelBuilder.Entity<ItemBin>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.LocationId }).IsUnique().HasFilter(Kept);
            e.Property(x => x.BinCode).HasMaxLength(Models.Bin.CodeLength);
            e.HasOne(x => x.Bin).WithMany().HasForeignKey(x => x.BinId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Pricelists --startup-project src/Modules/MatBiz.Pricelists
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class PricelistsDesignTimeFactory : BizDesignTimeFactory<PricelistsDbContext>;
