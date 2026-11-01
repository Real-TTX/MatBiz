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

    /// <summary>One or two sentences for lists, offers and a shop; <see cref="Description"/> is the long text (simple formatting, see ProductText).</summary>
    public string? ShortDescription { get; set; }

    public string? Manufacturer { get; set; }

    /// <summary>The number of the article at its manufacturer (MPN).</summary>
    public string? ManufacturerNumber { get; set; }

    /// <summary>Only for goods, in centimetres.</summary>
    public decimal? LengthCm { get; set; }

    public decimal? WidthCm { get; set; }

    public decimal? HeightCm { get; set; }

    /// <summary>How many units come in one package (VPE).</summary>
    public decimal? PackagingUnit { get; set; }

    /// <summary>The customs tariff number (8 digits in the EU).</summary>
    public string? CustomsTariff { get; set; }

    /// <summary>The country of origin (two letters).</summary>
    public string? CountryOfOrigin { get; set; }

    public string? CustomValues { get; set; }

    /// <summary>The custom values as text (a column the database computes), for the search; never written.</summary>
    public string? CustomText { get; private set; }

    public List<ProductImage> Images { get; set; } = [];

    public List<ProductPrice> Prices { get; set; } = [];

    /// <summary>The main article of a variant (a variant is a full article: own number, EAN, price, stock).</summary>
    public long? ParentId { get; set; }

    public Product? Parent { get; set; }

    /// <summary>On a main article: the attributes and their values (JSON <c>[{"name": "Größe", "values": ["S", "M"]}]</c>).</summary>
    public string? VariantOptions { get; set; }

    /// <summary>On a variant: its values (JSON <c>{"Größe": "M", "Farbe": "Rot"}</c>).</summary>
    public string? VariantValues { get; set; }

    /// <summary>The condition (a key of the value list <c>products.condition</c>: neu, gebraucht, b-ware …); only for goods.</summary>
    public string? Condition { get; set; }

    /// <summary>What a buyer of a used piece should know: traces of use, what is missing, what was repaired.</summary>
    public string? ConditionNote { get; set; }

    public string? SerialNumber { get; set; }

    /// <summary>A single piece (a used device, a demo unit): there is exactly one, so a sale on one channel ends the offers on all the others.</summary>
    public bool IsUnique { get; set; }

    /// <summary>Margin scheme (Differenzbesteuerung, § 25a UStG): the sales price is the final price, documents show no VAT for it.</summary>
    public bool MarginScheme { get; set; }

    /// <summary>The former price a shop shows struck through (net, like the sales price; "Streichpreis", Shopify: compare-at price).</summary>
    public decimal? CompareAtPrice { get; set; }

    /// <summary>The address part in a shop (<c>thorens-td-160</c>), unique per tenant; made from the name when empty.</summary>
    public string? Handle { get; set; }

    public string? SeoTitle { get; set; }

    public string? SeoDescription { get; set; }
}

/// <summary>
/// A further price of an article: from a quantity on, optionally only for a customer group (a key of <c>crm.group</c>) and a period. The lowest price that
/// fits wins; without one the sales price counts.
/// </summary>
public class ProductPrice : TenantEntity
{
    public long ProductId { get; set; }

    public Product? Product { get; set; }

    public decimal MinQuantity { get; set; } = 1m;

    public decimal Price { get; set; }

    public string? CustomerGroup { get; set; }

    public DateOnly? ValidFrom { get; set; }

    public DateOnly? ValidTo { get; set; }
}

/// <summary>A PDF that belongs to an article: a data sheet, a manual, a certificate.</summary>
public class ProductAttachment : TenantEntity
{
    public long ProductId { get; set; }

    public Product? Product { get; set; }

    public string StorageKey { get; set; } = "";

    public string FileName { get; set; } = "";

    public string Title { get; set; } = "";

    public long Size { get; set; }
}

public enum RelationKind
{
    Accessory,
    Alternative,
    SparePart,
}

/// <summary>Another article that belongs to this one: an accessory, an alternative, a spare part (each pair once per kind).</summary>
public class ProductRelation : TenantEntity
{
    public long ProductId { get; set; }

    public Product? Product { get; set; }

    public long RelatedId { get; set; }

    public Product? Related { get; set; }

    public RelationKind Kind { get; set; }
}

/// <summary>A picture of an article; exactly one is the main picture while there are any.</summary>
public class ProductImage : TenantEntity
{
    public long ProductId { get; set; }

    public Product? Product { get; set; }

    /// <summary>The key of the file in the image store (never a name from the browser).</summary>
    public string StorageKey { get; set; } = "";

    public string ContentType { get; set; } = "";

    public string FileName { get; set; } = "";

    public long Size { get; set; }

    public string? AltText { get; set; }

    public int SortOrder { get; set; }

    public bool IsMain { get; set; }
}

/// <summary>A category of articles in a tree (a parent and its children); the order sorts the siblings.</summary>
public class ProductCategory : TenantEntity
{
    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public int SortOrder { get; set; }

    public long? ParentId { get; set; }

    public ProductCategory? Parent { get; set; }

    /// <summary>The picture of the category (a key of the image store) and its type.</summary>
    public string? ImageKey { get; set; }

    public string? ImageType { get; set; }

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

    public DbSet<ProductImage> ProductImage => Set<ProductImage>();

    public DbSet<ProductPrice> ProductPrice => Set<ProductPrice>();

    public DbSet<ProductRelation> ProductRelation => Set<ProductRelation>();

    public DbSet<ProductAttachment> ProductAttachment => Set<ProductAttachment>();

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
            e.Property(x => x.ShortDescription).HasMaxLength(500);
            e.Property(x => x.Manufacturer).HasMaxLength(200);
            e.Property(x => x.ManufacturerNumber).HasMaxLength(100);
            e.Property(x => x.LengthCm).HasColumnType("numeric(10,2)");
            e.Property(x => x.WidthCm).HasColumnType("numeric(10,2)");
            e.Property(x => x.HeightCm).HasColumnType("numeric(10,2)");
            e.Property(x => x.PackagingUnit).HasColumnType("numeric(12,3)");
            e.Property(x => x.CustomsTariff).HasMaxLength(20);
            e.Property(x => x.CountryOfOrigin).HasMaxLength(2);
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.Property(x => x.CustomText).HasComputedColumnSql("\"CustomValues\"::text", stored: true);
            e.Property(x => x.VariantOptions).HasColumnType("jsonb");
            e.Property(x => x.VariantValues).HasColumnType("jsonb");
            e.HasIndex(x => x.ParentId);
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Condition).HasMaxLength(60);
            e.Property(x => x.ConditionNote).HasMaxLength(4000);
            e.Property(x => x.SerialNumber).HasMaxLength(100);
            e.HasIndex(x => new { x.TenantId, x.SerialNumber });
            e.Property(x => x.CompareAtPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.Handle).HasMaxLength(120);
            e.HasIndex(x => new { x.TenantId, x.Handle }).IsUnique().HasFilter("\"UpdateState\" <> 0 AND \"Handle\" IS NOT NULL");
            e.Property(x => x.SeoTitle).HasMaxLength(120);
            e.Property(x => x.SeoDescription).HasMaxLength(320);
        });
        b.Entity<ProductPrice>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId });
            e.Property(x => x.MinQuantity).HasColumnType("numeric(12,3)");
            e.Property(x => x.Price).HasColumnType("numeric(18,4)");
            e.Property(x => x.CustomerGroup).HasMaxLength(60);
            e.HasOne(x => x.Product).WithMany(x => x.Prices).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ProductAttachment>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId });
            e.Property(x => x.StorageKey).HasMaxLength(100);
            e.Property(x => x.FileName).HasMaxLength(200);
            e.Property(x => x.Title).HasMaxLength(200);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ProductRelation>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId, x.RelatedId, x.Kind }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Related).WithMany().HasForeignKey(x => x.RelatedId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ProductImage>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId });
            e.Property(x => x.StorageKey).HasMaxLength(100);
            e.Property(x => x.ContentType).HasMaxLength(50);
            e.Property(x => x.FileName).HasMaxLength(200);
            e.Property(x => x.AltText).HasMaxLength(200);
            e.HasOne(x => x.Product).WithMany(x => x.Images).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ProductCategory>(e =>
        {
            // Unique among its siblings (a root category has no parent: the NULLs count as equal).
            e.HasIndex(x => new { x.TenantId, x.ParentId, x.Name }).IsUnique().AreNullsDistinct(false).HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.ImageKey).HasMaxLength(100);
            e.Property(x => x.ImageType).HasMaxLength(50);
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class ProductsDesignFactory() : ModuleDesignTimeFactory<ProductsDbContext>(ProductsDbContext.SchemaName);
