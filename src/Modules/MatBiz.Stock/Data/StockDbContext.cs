using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Data;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace MatBiz.Stock.Data;

/// <summary>
/// The database of the module <c>stock</c>, schema <c>stock</c>: locations, levels, the journal, reservations and stocktakes. It refuses to change
/// or delete a line of the journal and a stocktake that was posted.
/// </summary>
internal sealed class StockDbContext(DbContextOptions<StockDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "stock";

    private const string QuantityType = "numeric(14,3)";

    private const string CostType = "numeric(18,6)";

    public override string Schema => SchemaName;

    public DbSet<Location> Location => Set<Location>();

    public DbSet<StockLevel> StockLevel => Set<StockLevel>();

    public DbSet<StockSetting> StockSetting => Set<StockSetting>();

    public DbSet<StockMovement> StockMovement => Set<StockMovement>();

    public DbSet<StockBooking> StockBooking => Set<StockBooking>();

    public DbSet<StockReservation> StockReservation => Set<StockReservation>();

    public DbSet<Stocktake> Stocktake => Set<Stocktake>();

    public DbSet<StocktakeLine> StocktakeLine => Set<StocktakeLine>();

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();
        if (ChangeTracker.Entries<StockMovement>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("The journal of the stock is append-only: a movement is never changed or deleted.");
        }

        if (ChangeTracker.Entries<Stocktake>().Any(e => e.State is EntityState.Modified or EntityState.Deleted && WasPosted(e))
            || ChangeTracker.Entries<StocktakeLine>().Any(e => e.State is not EntityState.Unchanged && e.Entity.Stocktake is { } parent && WasPosted(Entry(parent))))
        {
            throw new InvalidOperationException("A posted stocktake never changes.");
        }

        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Whether the stocktake was posted before the changes that wait to be saved.</summary>
    private static bool WasPosted(EntityEntry<Stocktake> entry) =>
        entry.State != EntityState.Added && entry.Property(s => s.Status).OriginalValue == StocktakeStatus.Posted;

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Location>(e =>
        {
            // a deleted location frees its code; one default per company, whatever two saves at once do
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => x.CompanyId, "IX_Location_Default").IsUnique().HasFilter("\"IsDefault\" AND \"UpdateState\" <> 0");
            e.Property(x => x.Code).HasMaxLength(Models.Location.CodeLength);
            e.Property(x => x.Name).HasMaxLength(Models.Location.NameLength);
            e.Property(x => x.Address).HasMaxLength(Models.Location.AddressLength);
        });
        modelBuilder.Entity<StockLevel>(e =>
        {
            // the ON CONFLICT of the atomic booking (StockLedger)
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.LocationId }).IsUnique();
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StockSetting>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId }).IsUnique();
            e.Property(x => x.ReorderLevel).HasColumnType(QuantityType);
            e.Property(x => x.TargetLevel).HasColumnType(QuantityType);
            e.Property(x => x.AverageCost).HasColumnType(CostType);
        });
        modelBuilder.Entity<StockMovement>(e =>
        {
            // an event, or a booking of another module, writes a line of an item at a location once
            e.HasIndex(x => new { x.CompanyId, x.EventId, x.ItemId, x.LocationId, x.LineNo }).IsUnique().HasFilter("\"EventId\" IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.Id });
            e.HasIndex(x => new { x.CompanyId, x.CreateDate });
            e.HasIndex(x => new { x.CompanyId, x.ReferenceType, x.ReferenceId });
            e.HasIndex(x => x.LocationId);
            e.Property(x => x.ItemNumber).HasMaxLength(Models.StockMovement.ItemNumberLength);
            e.Property(x => x.ItemName).HasMaxLength(Models.StockMovement.ItemNameLength);
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.Property(x => x.Balance).HasColumnType(QuantityType);
            e.Property(x => x.UnitCost).HasColumnType(CostType);
            e.Property(x => x.ReferenceType).HasMaxLength(Models.StockMovement.ReferenceTypeLength);
            e.Property(x => x.ReferenceLabel).HasMaxLength(Models.StockMovement.ReferenceLabelLength);
            e.Property(x => x.Note).HasMaxLength(Models.StockMovement.NoteLength);
            e.Property(x => x.Extensions).HasColumnType("jsonb");
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StockBooking>(e => e.HasIndex(x => new { x.CompanyId, x.Key }).IsUnique());
        modelBuilder.Entity<StockReservation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.OrderId, x.OrderLineId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.ItemId });
            e.HasIndex(x => x.LocationId);
            e.Property(x => x.ReferenceType).HasMaxLength(Models.StockMovement.ReferenceTypeLength).HasDefaultValue(Contracts.Sales.SalesDocuments.Order);
            e.Property(x => x.OrderNumber).HasMaxLength(100);
            e.Property(x => x.ItemNumber).HasMaxLength(Models.StockMovement.ItemNumberLength);
            e.Property(x => x.ItemName).HasMaxLength(Models.StockMovement.ItemNameLength);
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Stocktake>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.LocationId }, "IX_Stocktake_Open").IsUnique().HasFilter("\"Status\" = 'Open' AND \"UpdateState\" <> 0");
            e.HasIndex(x => x.LocationId);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StocktakeLine>(e =>
        {
            e.HasIndex(x => new { x.StocktakeId, x.ItemId }).IsUnique();
            e.Property(x => x.ItemNumber).HasMaxLength(Models.StockMovement.ItemNumberLength);
            e.Property(x => x.ItemName).HasMaxLength(Models.StockMovement.ItemNameLength);
            e.Property(x => x.Expected).HasColumnType(QuantityType);
            e.Property(x => x.Counted).HasColumnType(QuantityType);
            e.HasOne(x => x.Stocktake).WithMany(x => x.Lines).HasForeignKey(x => x.StocktakeId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Stock --startup-project src/Modules/MatBiz.Stock
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class StockDesignTimeFactory : BizDesignTimeFactory<StockDbContext>;
