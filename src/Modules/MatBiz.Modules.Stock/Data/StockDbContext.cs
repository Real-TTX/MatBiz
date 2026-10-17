using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Stock.Data;

public enum MovementKind
{
    /// <summary>Goods that arrived (a goods receipt of purchasing, or booked by hand).</summary>
    Receipt,
    /// <summary>Goods that left (a completed sales order, or booked by hand).</summary>
    Issue,
    /// <summary>The difference of an inventory count.</summary>
    Adjustment,
    /// <summary>From one warehouse to another (two movements, out and in).</summary>
    Transfer,
}

/// <summary>A place where goods are kept. Every tenant has at least one; the default one takes the goods that come from other modules.</summary>
public class Warehouse : TenantEntity
{
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";

    public string? Address { get; set; }

    public bool IsDefault { get; set; }
}

/// <summary>The quantity of one article in one warehouse (the sum of its movements, kept up to date with each one).</summary>
public class StockLevel : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long ProductId { get; set; }

    public long WarehouseId { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>What is kept of an article in all warehouses together: the reorder point (below it, the article is short).</summary>
public class StockSetting : TenantEntity
{
    public long ProductId { get; set; }

    /// <summary>The reorder point; null = not watched.</summary>
    public decimal? MinQuantity { get; set; }

    /// <summary>Whether the last movement left the article below its reorder point (an event is published when that changes).</summary>
    public bool IsLow { get; set; }
}

/// <summary>One line of the stock journal: an article came or went. Never changed, never deleted; a mistake is corrected by a new movement.</summary>
public class StockMovement : AuditedEntity, ITenantOwned
{
    public long TenantId { get; set; }

    public long ProductId { get; set; }

    public long WarehouseId { get; set; }

    public MovementKind Kind { get; set; }

    /// <summary>Positive in, negative out.</summary>
    public decimal Quantity { get; set; }

    /// <summary>The quantity in the warehouse after the movement.</summary>
    public decimal Balance { get; set; }

    public DateOnly MovementDate { get; set; }

    /// <summary>What caused it: <c>purchasing.order</c>, <c>sales.order</c> or null for a booking by hand.</summary>
    public string? ReferenceType { get; set; }

    public long? ReferenceId { get; set; }

    public string? ReferenceLabel { get; set; }

    public string? Note { get; set; }

    /// <summary>The event that caused it: an event delivered twice books once.</summary>
    public Guid? EventId { get; set; }
}

/// <summary>Quantities of an article held for a confirmed sales order until it is completed or cancelled.</summary>
public class StockReservation : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long OrderId { get; set; }

    public string OrderNumber { get; set; } = "";

    public long ProductId { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>The articles as this module knows them (goods only; services have no stock): written by the events of the module "products".</summary>
public class ProductRef : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long ProductId { get; set; }

    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public string Unit { get; set; } = "";

    public string Kind { get; set; } = "Goods";

    public string Status { get; set; } = "";

    public bool IsDeleted { get; set; }

    public DateTime EventDate { get; set; }
}

/// <summary>The database of the stock module: the schema <c>stock</c>, owned by this module alone.</summary>
public class StockDbContext(DbContextOptions<StockDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "stock";

    public override string Schema => SchemaName;

    protected override string Source => StockModule.ModuleId;

    public DbSet<Warehouse> Warehouse => Set<Warehouse>();

    public DbSet<StockLevel> StockLevel => Set<StockLevel>();

    public DbSet<StockSetting> StockSetting => Set<StockSetting>();

    public DbSet<StockMovement> StockMovement => Set<StockMovement>();

    public DbSet<StockReservation> StockReservation => Set<StockReservation>();

    public DbSet<ProductRef> ProductRef => Set<ProductRef>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Warehouse>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(100);
        });
        b.Entity<StockLevel>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId, x.WarehouseId }).IsUnique();
            e.Property(x => x.Quantity).HasColumnType("numeric(14,3)");
        });
        b.Entity<StockSetting>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.MinQuantity).HasColumnType("numeric(14,3)");
        });
        b.Entity<StockMovement>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId, x.Id });
            e.HasIndex(x => new { x.EventId, x.ProductId, x.WarehouseId }).IsUnique().HasFilter("\"EventId\" IS NOT NULL");
            e.Property(x => x.Quantity).HasColumnType("numeric(14,3)");
            e.Property(x => x.Balance).HasColumnType("numeric(14,3)");
            e.Property(x => x.ReferenceType).HasMaxLength(100);
            e.Property(x => x.ReferenceLabel).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(500);
        });
        b.Entity<StockReservation>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.OrderId });
            e.HasIndex(x => new { x.TenantId, x.ProductId });
            e.Property(x => x.Quantity).HasColumnType("numeric(14,3)");
        });
        b.Entity<ProductRef>().HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class StockDesignFactory() : ModuleDesignTimeFactory<StockDbContext>(StockDbContext.SchemaName);
