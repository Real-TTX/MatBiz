using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Invoicing.Data;

public enum InvoiceKind
{
    Invoice,
    /// <summary>A credit note: cancels an issued invoice (its lines with negative quantities).</summary>
    CreditNote,
}

/// <summary>Draft (may change, has no number yet) → Issued (fixed, numbered) → PartiallyPaid → Paid; an issued invoice is Cancelled by a credit note.</summary>
public enum InvoiceStatus
{
    Draft,
    Issued,
    PartiallyPaid,
    Paid,
    Cancelled,
}

/// <summary>
/// An invoice or a credit note. A draft can still change; issuing gives it the next number of its kind and fixes it for good (a mistake is undone
/// by a credit note, never by changing it). The customer is copied in; the totals are computed from the lines.
/// </summary>
public class Invoice : TenantEntity
{
    public InvoiceKind Kind { get; set; }

    /// <summary>Empty while a draft: numbers are given in the order of issue, without gaps.</summary>
    public string? Number { get; set; }

    public InvoiceStatus Status { get; set; }

    public long CustomerId { get; set; }

    public string CustomerNumber { get; set; } = "";

    public string CustomerName { get; set; } = "";

    /// <summary>An extra line of the billing address (a department, "c/o …").</summary>
    public string? AddressAddition { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    public string? CustomerVatId { get; set; }

    public DateOnly InvoiceDate { get; set; }

    /// <summary>When the goods were delivered or the work was done (required on an invoice).</summary>
    public DateOnly? ServiceDate { get; set; }

    public DateOnly? DueDate { get; set; }

    /// <summary>The sales order it bills (no foreign key: another module owns it).</summary>
    public long? OrderId { get; set; }

    public string? OrderNumber { get; set; }

    public string? CustomerReference { get; set; }

    /// <summary>The invoice a credit note cancels.</summary>
    public long? CancelsId { get; set; }

    public string? CancelsNumber { get; set; }

    public string? Introduction { get; set; }

    public string? Terms { get; set; }

    public string? CustomValues { get; set; }

    public string? Remarks { get; set; }

    public string Currency { get; set; } = "EUR";

    public decimal NetTotal { get; set; }

    public decimal VatTotal { get; set; }

    public decimal GrossTotal { get; set; }

    public decimal PaidAmount { get; set; }

    public DateTime? IssuedDate { get; set; }

    public List<InvoiceLine> Lines { get; set; } = [];

    public List<Payment> Payments { get; set; } = [];
}

public class InvoiceLine : TenantEntity
{
    public long InvoiceId { get; set; }

    public Invoice? Invoice { get; set; }

    public int Position { get; set; }

    public long? ProductId { get; set; }

    public string? ProductNumber { get; set; }

    public string Description { get; set; } = "";

    public decimal Quantity { get; set; } = 1m;

    public string Unit { get; set; } = "Stück";

    public decimal UnitPrice { get; set; }

    public decimal DiscountPercent { get; set; }

    public decimal VatRate { get; set; } = 19m;

    public decimal NetAmount { get; set; }

    /// <summary>Differenzbesteuerung (§ 25a UStG): the price is the final price, the line shows no VAT (its rate is 0).</summary>
    public bool MarginScheme { get; set; }
}

/// <summary>Money that came in for an invoice.</summary>
public class Payment : TenantEntity
{
    public long InvoiceId { get; set; }

    public Invoice? Invoice { get; set; }

    public DateOnly PaymentDate { get; set; }

    public decimal Amount { get; set; }

    /// <summary>Bank transfer, cash, card …</summary>
    public string? Method { get; set; }

    /// <summary>The text of the bank statement.</summary>
    public string? Reference { get; set; }
}

/// <summary>The customers as this module knows them (from the events of "crm").</summary>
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

    /// <summary>The further addresses of the customer (JSON as the customer events carry them).</summary>
    public string? Addresses { get; set; }

    public string? VatId { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime EventDate { get; set; }
}

/// <summary>The sales orders as this module knows them (from the events of "sales"), with their lines as JSON.</summary>
public class OrderRef : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long OrderId { get; set; }

    public string Number { get; set; } = "";

    public string Status { get; set; } = "";

    public long CustomerId { get; set; }

    public string CustomerName { get; set; } = "";

    public string? CustomerReference { get; set; }

    public decimal NetTotal { get; set; }

    public string LinesJson { get; set; } = "[]";

    public DateTime EventDate { get; set; }
}

/// <summary>The articles as this module knows them (from the events of "products").</summary>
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

    /// <summary>The article is sold under the margin scheme (§ 25a UStG).</summary>
    public bool MarginScheme { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime EventDate { get; set; }
}

public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the invoicing module: the schema <c>invoicing</c>, owned by this module alone.</summary>
public class InvoicingDbContext(DbContextOptions<InvoicingDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "invoicing";

    public override string Schema => SchemaName;

    protected override string Source => InvoicingModule.ModuleId;

    public DbSet<Invoice> Invoice => Set<Invoice>();

    public DbSet<InvoiceLine> InvoiceLine => Set<InvoiceLine>();

    public DbSet<Payment> Payment => Set<Payment>();

    public DbSet<CustomerRef> CustomerRef => Set<CustomerRef>();

    public DbSet<OrderRef> OrderRef => Set<OrderRef>();

    public DbSet<ProductRef> ProductRef => Set<ProductRef>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Invoice>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"Number\" IS NOT NULL");
            e.HasIndex(x => new { x.TenantId, x.Status, x.DueDate });
            e.HasIndex(x => new { x.TenantId, x.OrderId });
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.Currency).HasMaxLength(3);
            foreach (var p in new[] { nameof(Data.Invoice.NetTotal), nameof(Data.Invoice.VatTotal), nameof(Data.Invoice.GrossTotal), nameof(Data.Invoice.PaidAmount) })
            {
                e.Property(p).HasColumnType("numeric(18,2)");
            }
        });
        b.Entity<InvoiceLine>(e =>
        {
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.Quantity).HasColumnType("numeric(12,3)");
            e.Property(x => x.UnitPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.DiscountPercent).HasColumnType("numeric(5,2)");
            e.Property(x => x.VatRate).HasColumnType("numeric(5,2)");
            e.Property(x => x.NetAmount).HasColumnType("numeric(18,2)");
            e.HasOne(x => x.Invoice).WithMany(x => x.Lines).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Payment>(e =>
        {
            e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
            e.Property(x => x.Method).HasMaxLength(50);
            e.Property(x => x.Reference).HasMaxLength(200);
            e.HasOne(x => x.Invoice).WithMany(x => x.Payments).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<CustomerRef>().HasIndex(x => new { x.TenantId, x.CustomerId }).IsUnique();
        b.Entity<CustomerRef>().Property(x => x.Addresses).HasColumnType("jsonb");
        b.Entity<OrderRef>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.OrderId }).IsUnique();
            e.Property(x => x.NetTotal).HasColumnType("numeric(18,2)");
            e.Property(x => x.LinesJson).HasColumnType("jsonb");
        });
        b.Entity<ProductRef>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique();
            e.Property(x => x.SalesPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.VatRate).HasColumnType("numeric(5,2)");
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class InvoicingDesignFactory() : ModuleDesignTimeFactory<InvoicingDbContext>(InvoicingDbContext.SchemaName);
