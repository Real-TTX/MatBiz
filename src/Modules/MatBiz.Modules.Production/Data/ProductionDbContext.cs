using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Production.Data;

public enum OrderStatus
{
    Planned,
    Started,
    Completed,
    Cancelled,
}

/// <summary>The bill of materials of an article: which components (and how many of each) make one unit of it.</summary>
public class Bom : TenantEntity
{
    public long ProductId { get; set; }

    public string? Notes { get; set; }

    public List<BomLine> Lines { get; set; } = [];
}

public class BomLine : TenantEntity
{
    public long BomId { get; set; }

    public Bom? Bom { get; set; }

    public long ComponentId { get; set; }

    /// <summary>Per unit of the finished article.</summary>
    public decimal Quantity { get; set; }
}

/// <summary>A production order: make a quantity of an article; the components are copied from its bill of materials when the order is made.</summary>
public class ProductionOrder : TenantEntity
{
    public string Number { get; set; } = "";

    public long ProductId { get; set; }

    public string ProductNumber { get; set; } = "";

    public string ProductName { get; set; } = "";

    public string Unit { get; set; } = "";

    public decimal Quantity { get; set; }

    public OrderStatus Status { get; set; }

    public DateOnly? PlannedStart { get; set; }

    public DateOnly? DueDate { get; set; }

    public DateOnly? CompletedDate { get; set; }

    public string? Notes { get; set; }

    public string? CancelReason { get; set; }

    public List<OrderComponent> Components { get; set; } = [];
}

/// <summary>A component of a production order: the quantity for the whole order.</summary>
public class OrderComponent : TenantEntity
{
    public long OrderId { get; set; }

    public ProductionOrder? Order { get; set; }

    public long ComponentId { get; set; }

    public string ComponentNumber { get; set; } = "";

    public string ComponentName { get; set; } = "";

    public string Unit { get; set; } = "";

    public decimal Quantity { get; set; }
}

/// <summary>The articles as this module knows them: a read model written only by the events of the module "products".</summary>
public class ProductRef : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long ProductId { get; set; }

    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public string Unit { get; set; } = "";

    public string Kind { get; set; } = "";

    public string Status { get; set; } = "";

    public bool IsDeleted { get; set; }

    public DateTime EventDate { get; set; }
}

public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the production module: the schema <c>production</c>, owned by this module alone.</summary>
public class ProductionDbContext(DbContextOptions<ProductionDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "production";

    public override string Schema => SchemaName;

    protected override string Source => ProductionModule.ModuleId;

    public DbSet<Bom> Bom => Set<Bom>();

    public DbSet<BomLine> BomLine => Set<BomLine>();

    public DbSet<ProductionOrder> ProductionOrder => Set<ProductionOrder>();

    public DbSet<OrderComponent> OrderComponent => Set<OrderComponent>();

    public DbSet<ProductRef> ProductRef => Set<ProductRef>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Bom>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Notes).HasMaxLength(2000);
        });
        b.Entity<BomLine>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.BomId });
            e.Property(x => x.Quantity).HasColumnType("numeric(12,3)");
            e.HasOne(x => x.Bom).WithMany(x => x.Lines).HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ProductionOrder>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.ProductNumber).HasMaxLength(40);
            e.Property(x => x.ProductName).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(40);
            e.Property(x => x.Quantity).HasColumnType("numeric(12,3)");
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
        });
        b.Entity<OrderComponent>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.OrderId });
            e.Property(x => x.ComponentNumber).HasMaxLength(40);
            e.Property(x => x.ComponentName).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(40);
            e.Property(x => x.Quantity).HasColumnType("numeric(14,3)");
            e.HasOne(x => x.Order).WithMany(x => x.Components).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ProductRef>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique();
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class ProductionDesignFactory() : ModuleDesignTimeFactory<ProductionDbContext>(ProductionDbContext.SchemaName);
