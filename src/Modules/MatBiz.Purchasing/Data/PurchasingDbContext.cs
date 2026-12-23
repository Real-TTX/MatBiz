using MatBiz.Kernel.Data;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Data;

/// <summary>
/// The database of the module <c>purchasing</c>, schema <c>purchasing</c>: what items cost at suppliers and what the company knows of a supplier. Orders
/// and goods receipts are documents of the core and not here.
/// </summary>
internal sealed class PurchasingDbContext(DbContextOptions<PurchasingDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "purchasing";

    public override string Schema => SchemaName;

    public DbSet<SupplierCondition> SupplierCondition => Set<SupplierCondition>();

    public DbSet<SupplierProfile> SupplierProfile => Set<SupplierProfile>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SupplierCondition>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.ItemId }).IsUnique().HasFilter("\"UpdateState\" <> 0");

            // one preferred supplier of an item, whatever two saves at once do
            e.HasIndex(x => new { x.CompanyId, x.ItemId }, "IX_SupplierCondition_Preferred").IsUnique().HasFilter("\"IsPreferred\" AND \"UpdateState\" <> 0");
            e.HasIndex(x => new { x.CompanyId, x.ItemId });
            e.Property(x => x.SupplierSku).HasMaxLength(Models.SupplierCondition.SkuLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Price).HasColumnType("numeric(18,4)");
            e.Property(x => x.MinQuantity).HasColumnType("numeric(14,3)");
        });
        modelBuilder.Entity<SupplierProfile>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.SupplierId }).IsUnique();
            e.Property(x => x.CustomerAccount).HasMaxLength(Models.SupplierProfile.AccountLength);
            e.Property(x => x.BlockReason).HasMaxLength(Models.SupplierProfile.ReasonLength);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Purchasing --startup-project
/// src/Modules/MatBiz.Purchasing --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class PurchasingDesignTimeFactory : BizDesignTimeFactory<PurchasingDbContext>;
