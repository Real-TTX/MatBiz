using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Data;

public enum ProductKind
{
    /// <summary>Something that is stored and shipped: it has a weight and a GTIN.</summary>
    Goods,
    /// <summary>Work or a licence: no stock, no weight.</summary>
    Service,
}

public enum ProductStatus
{
    Active,
    Inactive,
    /// <summary>No longer sold; kept for old orders and invoices.</summary>
    Discontinued,
}

/// <summary>An article of a tenant: goods or a service, with a number of its own (prefix and running number, per tenant).</summary>
public class Product : TenantEntity
{
    public string Number { get; set; } = "";

    public ProductKind Kind { get; set; } = ProductKind.Goods;

    public ProductStatus Status { get; set; } = ProductStatus.Active;

    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public long? CategoryId { get; set; }

    public ProductCategory? Category { get; set; }

    /// <summary>The unit it is sold in (Stück, Stunde, kg …): one of the units of the settings.</summary>
    public string Unit { get; set; } = "Stück";

    /// <summary>The net sales price per unit.</summary>
    public decimal? SalesPrice { get; set; }

    /// <summary>The net purchase price; only people with the right "Einkaufspreise" see and change it.</summary>
    public decimal? PurchasePrice { get; set; }

    /// <summary>The VAT rate in percent (19, 7, 0).</summary>
    public decimal VatRate { get; set; } = 19m;

    /// <summary>Only for goods: EAN/GTIN with 8, 12, 13 or 14 digits and a valid check digit.</summary>
    public string? Gtin { get; set; }

    /// <summary>Only for goods, in kilograms.</summary>
    public decimal? WeightKg { get; set; }

    public List<string> Tags { get; set; } = [];

    public string? Remarks { get; set; }
}

/// <summary>A category of articles (flat; the order decides the list of the filter).</summary>
public class ProductCategory : TenantEntity
{
    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public int SortOrder { get; set; }

    public List<Product> Products { get; set; } = [];
}

/// <summary>A running number per tenant (article numbers): taken with one atomic statement.</summary>
public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the article module: the schema <c>products</c>, owned by this module alone.</summary>
public class ProductsDbContext(DbContextOptions<ProductsDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "products";

    public override string Schema => SchemaName;

    protected override string Source => ProductsModule.ModuleId;

    public DbSet<Product> Product => Set<Product>();

    public DbSet<ProductCategory> ProductCategory => Set<ProductCategory>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Product>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.Name });
            e.HasIndex(x => new { x.TenantId, x.Gtin });
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.Gtin).HasMaxLength(14);
            e.Property(x => x.SalesPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.PurchasePrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.VatRate).HasColumnType("numeric(5,2)");
            e.Property(x => x.WeightKg).HasColumnType("numeric(12,3)");
            e.HasOne(x => x.Category).WithMany(x => x.Products).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<ProductCategory>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Name).HasMaxLength(100);
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class ProductsDesignFactory() : ModuleDesignTimeFactory<ProductsDbContext>(ProductsDbContext.SchemaName);
