using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Suppliers.Data;

public enum SupplierStatus
{
    Active,
    /// <summary>Temporarily not to be ordered from (quality, payment dispute …).</summary>
    Blocked,
    Inactive,
}

/// <summary>A supplier of a tenant, with a number of its own (prefix and running number, per tenant).</summary>
public class Supplier : TenantEntity
{
    public string Number { get; set; } = "";

    public SupplierStatus Status { get; set; } = SupplierStatus.Active;

    public string Name { get; set; } = "";

    public string? ContactName { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Website { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    /// <summary>ISO code with two letters (DE, AT …).</summary>
    public string? Country { get; set; }

    public string? VatId { get; set; }

    /// <summary>Our customer number at the supplier.</summary>
    public string? CustomerAccount { get; set; }

    /// <summary>Days until an invoice is due.</summary>
    public int PaymentTermDays { get; set; } = 30;

    /// <summary>Only when blocked: why.</summary>
    public string? BlockReason { get; set; }

    public List<string> Tags { get; set; } = [];

    public string? Remarks { get; set; }

    public string? CustomValues { get; set; }

    /// <summary>The custom values as text (a column the database computes), for the search; never written.</summary>
    public string? CustomText { get; private set; }

    /// <summary>The same company in the CRM (no foreign key: another module owns it) and its name when it was linked.</summary>
    public long? CompanyId { get; set; }

    public string? CompanyName { get; set; }

    public List<SupplierPrice> Prices { get; set; } = [];
}

/// <summary>What a supplier asks for an article: its own article number, the net price, the minimum quantity and the delivery time.</summary>
public class SupplierPrice : TenantEntity
{
    public long SupplierId { get; set; }

    public Supplier? Supplier { get; set; }

    /// <summary>The id of the article in the module "products" (no foreign key: another module owns it).</summary>
    public long ProductId { get; set; }

    public string? SupplierSku { get; set; }

    public decimal Price { get; set; }

    public decimal MinQuantity { get; set; } = 1m;

    public int? LeadTimeDays { get; set; }

    /// <summary>The supplier to order this article from by default; one per article.</summary>
    public bool IsPreferred { get; set; }
}

/// <summary>
/// The articles as this module knows them: a read model, written only by the events of the module "products" (created, updated, deleted).
/// Articles that existed before this module was switched on appear with their next change.
/// </summary>
public class ProductRef : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long ProductId { get; set; }

    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public string Unit { get; set; } = "";

    public string Status { get; set; } = "";

    public bool IsDeleted { get; set; }

    /// <summary>The time of the event that wrote the row: an older event that arrives late changes nothing.</summary>
    public DateTime EventDate { get; set; }
}

/// <summary>A running number per tenant (supplier numbers): taken with one atomic statement.</summary>
public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the supplier module: the schema <c>suppliers</c>, owned by this module alone.</summary>
public class SuppliersDbContext(DbContextOptions<SuppliersDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "suppliers";

    public override string Schema => SchemaName;

    protected override string Source => SuppliersModule.ModuleId;

    public DbSet<Supplier> Supplier => Set<Supplier>();

    public DbSet<SupplierPrice> SupplierPrice => Set<SupplierPrice>();

    public DbSet<ProductRef> ProductRef => Set<ProductRef>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Supplier>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.Property(x => x.CustomText).HasComputedColumnSql("\"CustomValues\"::text", stored: true);
            e.Property(x => x.CompanyName).HasMaxLength(200);
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.Name });
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Country).HasMaxLength(2);
        });
        b.Entity<SupplierPrice>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.SupplierId, x.ProductId }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.ProductId });
            e.Property(x => x.Price).HasColumnType("numeric(18,4)");
            e.Property(x => x.MinQuantity).HasColumnType("numeric(12,3)");
            e.HasOne(x => x.Supplier).WithMany(x => x.Prices).HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ProductRef>().HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique();
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class SuppliersDesignFactory() : ModuleDesignTimeFactory<SuppliersDbContext>(SuppliersDbContext.SchemaName);
