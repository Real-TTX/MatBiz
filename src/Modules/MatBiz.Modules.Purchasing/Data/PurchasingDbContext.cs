using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Purchasing.Data;

/// <summary>The states of a purchase order: Draft → Ordered → PartiallyReceived → Received, or Cancelled before everything arrived.</summary>
public enum PurchaseStatus
{
    Draft,
    Ordered,
    PartiallyReceived,
    Received,
    Cancelled,
}

/// <summary>
/// A purchase order of a tenant to one supplier. The supplier is copied when the order is made (name, address, our customer number there), the
/// lines carry the supplier's prices and article numbers; the totals are computed by the service.
/// </summary>
public class PurchaseOrder : TenantEntity
{
    public string Number { get; set; } = "";

    public PurchaseStatus Status { get; set; } = PurchaseStatus.Draft;

    public long SupplierId { get; set; }

    public string SupplierNumber { get; set; } = "";

    public string SupplierName { get; set; } = "";

    public string? ContactName { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    public string? Email { get; set; }

    /// <summary>Our customer number at the supplier (printed on the order).</summary>
    public string? CustomerAccount { get; set; }

    public int PaymentTermDays { get; set; }

    public DateOnly OrderDate { get; set; }

    /// <summary>When the goods should arrive.</summary>
    public DateOnly? ExpectedDate { get; set; }

    /// <summary>The supplier's offer or confirmation number.</summary>
    public string? SupplierReference { get; set; }

    /// <summary>The text on the printed order (delivery address, instructions).</summary>
    public string? Notes { get; set; }

    /// <summary>Internal; never printed.</summary>
    public string? CustomValues { get; set; }

    public string? Remarks { get; set; }

    public string Currency { get; set; } = "EUR";

    public decimal NetTotal { get; set; }

    public decimal VatTotal { get; set; }

    public decimal GrossTotal { get; set; }

    public string? CancelReason { get; set; }

    public DateTime? StatusDate { get; set; }

    public List<PurchaseLine> Lines { get; set; } = [];
}

/// <summary>A line of a purchase order: an article (with the supplier's number and price) or free text; how much is ordered and how much arrived.</summary>
public class PurchaseLine : TenantEntity
{
    public long OrderId { get; set; }

    public PurchaseOrder? Order { get; set; }

    public int Position { get; set; }

    public long? ProductId { get; set; }

    public string? ProductNumber { get; set; }

    public string? SupplierSku { get; set; }

    public string Description { get; set; } = "";

    public decimal Quantity { get; set; } = 1m;

    public string Unit { get; set; } = "Stück";

    public decimal UnitPrice { get; set; }

    public decimal VatRate { get; set; } = 19m;

    public decimal NetAmount { get; set; }

    public decimal ReceivedQuantity { get; set; }
}

/// <summary>One delivery that arrived (a goods receipt): when, by whom (<c>CreateUserId</c>), with which note.</summary>
public class GoodsReceipt : TenantEntity
{
    public long OrderId { get; set; }

    public DateOnly ReceiptDate { get; set; }

    /// <summary>The number of the supplier's delivery note.</summary>
    public string? DeliveryNote { get; set; }

    public List<GoodsReceiptLine> Lines { get; set; } = [];
}

public class GoodsReceiptLine : TenantEntity, INotAudited
{
    public long GoodsReceiptId { get; set; }

    public GoodsReceipt? GoodsReceipt { get; set; }

    public long LineId { get; set; }

    public long? ProductId { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>The suppliers as this module knows them: a read model written only by the events of the module "suppliers".</summary>
public class SupplierRef : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long SupplierId { get; set; }

    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public string Status { get; set; } = "";

    public string? ContactName { get; set; }

    public string? Email { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    public string? CustomerAccount { get; set; }

    public int PaymentTermDays { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime EventDate { get; set; }
}

/// <summary>The articles as this module knows them: a read model written only by the events of the module "products".</summary>
public class ProductRef : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long ProductId { get; set; }

    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public string Unit { get; set; } = "";

    public string Status { get; set; } = "";

    public decimal VatRate { get; set; } = 19m;

    public bool IsDeleted { get; set; }

    public DateTime EventDate { get; set; }
}

/// <summary>What a supplier asks for an article: a read model written only by <c>suppliers.price.changed</c>.</summary>
public class PriceRef : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long SupplierId { get; set; }

    public long ProductId { get; set; }

    public decimal Price { get; set; }

    public decimal MinQuantity { get; set; } = 1m;

    public string? SupplierSku { get; set; }

    public bool IsPreferred { get; set; }

    public DateTime EventDate { get; set; }
}

public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the purchasing module: the schema <c>purchasing</c>, owned by this module alone.</summary>
public class PurchasingDbContext(DbContextOptions<PurchasingDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "purchasing";

    public override string Schema => SchemaName;

    protected override string Source => PurchasingModule.ModuleId;

    public DbSet<PurchaseOrder> PurchaseOrder => Set<PurchaseOrder>();

    public DbSet<PurchaseLine> PurchaseLine => Set<PurchaseLine>();

    public DbSet<GoodsReceipt> GoodsReceipt => Set<GoodsReceipt>();

    public DbSet<GoodsReceiptLine> GoodsReceiptLine => Set<GoodsReceiptLine>();

    public DbSet<SupplierRef> SupplierRef => Set<SupplierRef>();

    public DbSet<ProductRef> ProductRef => Set<ProductRef>();

    public DbSet<PriceRef> PriceRef => Set<PriceRef>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<PurchaseOrder>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.HasIndex(x => new { x.TenantId, x.SupplierId });
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.SupplierName).HasMaxLength(200);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.NetTotal).HasColumnType("numeric(18,2)");
            e.Property(x => x.VatTotal).HasColumnType("numeric(18,2)");
            e.Property(x => x.GrossTotal).HasColumnType("numeric(18,2)");
        });
        b.Entity<PurchaseLine>(e =>
        {
            e.HasIndex(x => new { x.OrderId, x.Position });
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.Quantity).HasColumnType("numeric(12,3)");
            e.Property(x => x.ReceivedQuantity).HasColumnType("numeric(12,3)");
            e.Property(x => x.UnitPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.VatRate).HasColumnType("numeric(5,2)");
            e.Property(x => x.NetAmount).HasColumnType("numeric(18,2)");
            e.HasOne(x => x.Order).WithMany(x => x.Lines).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<GoodsReceipt>().HasIndex(x => new { x.TenantId, x.OrderId });
        b.Entity<GoodsReceiptLine>(e =>
        {
            e.Property(x => x.Quantity).HasColumnType("numeric(12,3)");
            e.HasOne(x => x.GoodsReceipt).WithMany(x => x.Lines).HasForeignKey(x => x.GoodsReceiptId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<SupplierRef>().HasIndex(x => new { x.TenantId, x.SupplierId }).IsUnique();
        b.Entity<ProductRef>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique();
            e.Property(x => x.VatRate).HasColumnType("numeric(5,2)");
        });
        b.Entity<PriceRef>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.SupplierId, x.ProductId }).IsUnique();
            e.Property(x => x.Price).HasColumnType("numeric(18,4)");
            e.Property(x => x.MinQuantity).HasColumnType("numeric(12,3)");
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class PurchasingDesignFactory() : ModuleDesignTimeFactory<PurchasingDbContext>(PurchasingDbContext.SchemaName);
