using System.Globalization;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Tracking;
using MatBiz.Kernel.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Data;

/// <summary>The database of the module, schema <c>tracking</c>: how items are tracked, batches, serial numbers, their stock, the entries of every movement and what delivery notes claim.</summary>
internal sealed class TrackingDbContext(DbContextOptions<TrackingDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "tracking";

    private const string QuantityType = "numeric(14,3)";

    public override string Schema => SchemaName;

    public DbSet<ItemTracking> ItemTracking => Set<ItemTracking>();

    public DbSet<TrackingPosition> TrackingPosition => Set<TrackingPosition>();

    public DbSet<Batch> Batch => Set<Batch>();

    public DbSet<Serial> Serial => Set<Serial>();

    public DbSet<BatchLevel> BatchLevel => Set<BatchLevel>();

    public DbSet<TrackingEntry> TrackingEntry => Set<TrackingEntry>();

    public DbSet<TrackingClaim> TrackingClaim => Set<TrackingClaim>();

    /// <summary>
    /// Lets the running transaction alone change what is known of an item: who follows the journal, assigns numbers, changes a batch or how the item is tracked takes
    /// it first, so everything below it is read as the one before left it. Nobody who holds it waits for a lock of another module.
    /// </summary>
    public Task HoldItemAsync(Guid item, CancellationToken ct)
    {
        var key = LockKey(item);
        return Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }

    /// <summary>As <see cref="HoldItemAsync"/>, but does not wait: false while another transaction holds the item.</summary>
    public async Task<bool> TryHoldItemAsync(Guid item, CancellationToken ct)
    {
        var key = LockKey(item);
        return (await Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({key}, 0)) AS \"Value\"").ToListAsync(ct)).Single();
    }

    private string LockKey(Guid item) => $"{DatabaseSchema}.item:{CurrentCompanyId.ToString(CultureInfo.InvariantCulture)}:{item:N}";

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ItemTracking>(e => e.HasIndex(x => new { x.CompanyId, x.ItemAppId }).IsUnique());
        modelBuilder.Entity<TrackingPosition>(e => e.HasIndex(x => new { x.CompanyId, x.ItemAppId }).IsUnique());
        modelBuilder.Entity<Batch>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemAppId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.BestBefore }).HasFilter("\"BestBefore\" IS NOT NULL");
            e.Property(x => x.Number).HasMaxLength(TrackingRules.BatchLength);
            e.Property(x => x.SupplierBatch).HasMaxLength(Models.Batch.SupplierBatchLength);
            e.Property(x => x.Note).HasMaxLength(Models.Batch.NoteLength);
            e.Property(x => x.BlockReason).HasMaxLength(Models.Batch.ReasonLength);
        });
        modelBuilder.Entity<Serial>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemAppId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Number });
            e.HasOne(x => x.Batch).WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(TrackingRules.SerialLength);
        });
        modelBuilder.Entity<BatchLevel>(e =>
        {
            e.HasOne(x => x.Batch).WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.BatchId, x.LocationAppId }).IsUnique();
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.ToTable(t => t.HasCheckConstraint("CK_BatchLevel_NotNegative", "\"Quantity\" >= 0"));
        });
        modelBuilder.Entity<TrackingEntry>(e =>
        {
            e.HasOne(x => x.Batch).WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Serial).WithMany().HasForeignKey(x => x.SerialId).OnDelete(DeleteBehavior.Restrict);

            // what waits of a movement is one entry, and a serial number moves once with it
            e.HasIndex(x => new { x.CompanyId, x.MovementAppId }, "IX_TrackingEntry_Waiting").IsUnique()
                .HasFilter($"\"ReplacedById\" IS NULL AND \"State\" IN ('{nameof(TrackingEntryState.Open)}', '{nameof(TrackingEntryState.Conflict)}')");
            e.HasIndex(x => new { x.SerialId, x.MovementAppId }).IsUnique().HasFilter("\"SerialId\" IS NOT NULL AND \"ReplacedById\" IS NULL");
            e.HasIndex(x => new { x.CompanyId, x.MovementAppId });
            e.HasIndex(x => new { x.CompanyId, x.ItemAppId, x.Sequence });
            e.HasIndex(x => new { x.CompanyId, x.DocumentAppId, x.ItemAppId }).HasFilter("\"DocumentAppId\" IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.ReversalOfId }).HasFilter("\"ReversalOfId\" IS NOT NULL");
            e.HasIndex(x => x.BatchId);
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.Property(x => x.Unnamed).HasColumnType(QuantityType);
            e.Property(x => x.LocationName).HasMaxLength(Models.TrackingEntry.NameLength);
            e.Property(x => x.DocumentType).HasMaxLength(Models.TrackingEntry.KeyLength);
            e.Property(x => x.DocumentNumber).HasMaxLength(Models.TrackingEntry.LabelLength);
            e.Property(x => x.ContactName).HasMaxLength(Models.TrackingEntry.NameLength);
            e.Property(x => x.ReasonKey).HasMaxLength(Models.TrackingEntry.KeyLength);
        });
        modelBuilder.Entity<TrackingClaim>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemAppId, x.Number });
            e.HasIndex(x => new { x.CompanyId, x.DocumentAppId });
            e.Property(x => x.DocumentNumber).HasMaxLength(Models.TrackingEntry.LabelLength);
            e.Property(x => x.Number).HasMaxLength(TrackingRules.SerialLength);
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.ToTable(t => t.HasCheckConstraint("CK_TrackingClaim_Positive", "\"Quantity\" > 0"));
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Tracking --startup-project src/Modules/MatBiz.Tracking
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class TrackingDesignTimeFactory : BizDesignTimeFactory<TrackingDbContext>;
