using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Sales.Data;

public enum SalesKind
{
    Quote,
    Order,
}

/// <summary>The states of quotes (Draft → Sent → Accepted/Rejected) and orders (Open → Confirmed → Completed, or Cancelled).</summary>
public enum SalesStatus
{
    Draft,
    Sent,
    Accepted,
    Rejected,
    Open,
    Confirmed,
    Completed,
    Cancelled,
}

/// <summary>
/// A quote or an order of a tenant. The customer is copied when the document is made (name, address, VAT id), so a document stays what was sent even
/// when the customer changes later. The totals are computed from the lines by the service, never taken from outside.
/// </summary>
public class SalesDocument : TenantEntity
{
    public SalesKind Kind { get; set; }

    public string Number { get; set; } = "";

    public SalesStatus Status { get; set; }

    public long CustomerId { get; set; }

    public string CustomerNumber { get; set; } = "";

    public string CustomerName { get; set; } = "";

    /// <summary>An extra line of the billing address (a department, "c/o …").</summary>
    public string? AddressAddition { get; set; }

    /// <summary>The person at the customer the document is for ("z. Hd."), from its contacts.</summary>
    public string? ContactName { get; set; }

    public string? ContactEmail { get; set; }

    public string? CustomValues { get; set; }

    /// <summary>Where the goods go when it is not the billing address (from the default shipping address of the customer).</summary>
    public string? ShippingName { get; set; }

    public string? ShippingStreet { get; set; }

    public string? ShippingPostalCode { get; set; }

    public string? ShippingCity { get; set; }

    public string? ShippingCountry { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    public string? CustomerVatId { get; set; }

    public DateOnly DocumentDate { get; set; }

    /// <summary>Quotes: until when the offer stands.</summary>
    public DateOnly? ValidUntil { get; set; }

    /// <summary>Orders: when the goods or services are due.</summary>
    public DateOnly? DeliveryDate { get; set; }

    /// <summary>The order number or reference of the customer.</summary>
    public string? CustomerReference { get; set; }

    /// <summary>The text above the lines on the printed document.</summary>
    public string? Introduction { get; set; }

    /// <summary>The terms below the lines (payment, delivery).</summary>
    public string? Terms { get; set; }

    /// <summary>Internal; never printed.</summary>
    public string? Remarks { get; set; }

    public string Currency { get; set; } = "EUR";

    public decimal NetTotal { get; set; }

    public decimal VatTotal { get; set; }

    public decimal GrossTotal { get; set; }

    /// <summary>The quote an order was made from.</summary>
    public long? SourceId { get; set; }

    public string? CancelReason { get; set; }

    public DateTime? StatusDate { get; set; }

    public List<SalesLine> Lines { get; set; } = [];
}

/// <summary>A line of a document: an article (copied: number, text, unit, price, VAT) or free text, a quantity, a discount.</summary>
public class SalesLine : TenantEntity
{
    public long DocumentId { get; set; }

    public SalesDocument? Document { get; set; }

    public int Position { get; set; }

    /// <summary>The article in the module "products" (no foreign key: another module owns it); null for a free line.</summary>
    public long? ProductId { get; set; }

    public string? ProductNumber { get; set; }

    public string Description { get; set; } = "";

    public decimal Quantity { get; set; } = 1m;

    public string Unit { get; set; } = "Stück";

    public decimal UnitPrice { get; set; }

    public decimal DiscountPercent { get; set; }

    public decimal VatRate { get; set; } = 19m;

    /// <summary>Quantity × price − discount, rounded to cents.</summary>
    public decimal NetAmount { get; set; }

    /// <summary>Differenzbesteuerung (§ 25a UStG): the price is the final price, the line shows no VAT (its rate is 0).</summary>
    public bool MarginScheme { get; set; }
}

/// <summary>The customers as this module knows them: a read model written only by the events of the module "crm".</summary>
public class CustomerRef : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long CustomerId { get; set; }

    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public string Status { get; set; } = "";

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    public string? VatId { get; set; }

    /// <summary>The customer group (a key of <c>crm.group</c>): prices per group.</summary>
    public string? Group { get; set; }

    /// <summary>The further addresses of the customer (JSON as the customer events carry them).</summary>
    public string? Addresses { get; set; }

    /// <summary>The contact persons of the customer (JSON as the customer events carry them).</summary>
    public string? Contacts { get; set; }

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

    public decimal? SalesPrice { get; set; }

    public decimal VatRate { get; set; } = 19m;

    /// <summary>The further prices of the article (JSON as the article events carry them: minQuantity, price, customerGroup, validFrom, validTo).</summary>
    public string? Prices { get; set; }

    /// <summary>The article is sold under the margin scheme (§ 25a UStG).</summary>
    public bool MarginScheme { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime EventDate { get; set; }
}

/// <summary>A running number per tenant and kind of document.</summary>
public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the sales module: the schema <c>sales</c>, owned by this module alone.</summary>
public class SalesDbContext(DbContextOptions<SalesDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "sales";

    public override string Schema => SchemaName;

    protected override string Source => SalesModule.ModuleId;

    public DbSet<SalesDocument> SalesDocument => Set<SalesDocument>();

    public DbSet<SalesLine> SalesLine => Set<SalesLine>();

    public DbSet<CustomerRef> CustomerRef => Set<CustomerRef>();

    public DbSet<ProductRef> ProductRef => Set<ProductRef>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<SalesDocument>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.Kind, x.Status });
            e.HasIndex(x => new { x.TenantId, x.CustomerId });
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.NetTotal).HasColumnType("numeric(18,2)");
            e.Property(x => x.VatTotal).HasColumnType("numeric(18,2)");
            e.Property(x => x.GrossTotal).HasColumnType("numeric(18,2)");
        });
        b.Entity<SalesLine>(e =>
        {
            e.HasIndex(x => new { x.DocumentId, x.Position });
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.Quantity).HasColumnType("numeric(12,3)");
            e.Property(x => x.UnitPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.DiscountPercent).HasColumnType("numeric(5,2)");
            e.Property(x => x.VatRate).HasColumnType("numeric(5,2)");
            e.Property(x => x.NetAmount).HasColumnType("numeric(18,2)");
            e.HasOne(x => x.Document).WithMany(x => x.Lines).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<CustomerRef>().HasIndex(x => new { x.TenantId, x.CustomerId }).IsUnique();
        b.Entity<CustomerRef>().Property(x => x.Addresses).HasColumnType("jsonb");
        b.Entity<CustomerRef>().Property(x => x.Contacts).HasColumnType("jsonb");
        b.Entity<ProductRef>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique();
            e.Property(x => x.SalesPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.Prices).HasColumnType("jsonb");
            e.Property(x => x.VatRate).HasColumnType("numeric(5,2)");
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class SalesDesignFactory() : ModuleDesignTimeFactory<SalesDbContext>(SalesDbContext.SchemaName);
