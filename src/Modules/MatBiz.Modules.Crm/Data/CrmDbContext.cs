using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Data;

public enum CustomerKind
{
    Company,
    Person,
}

public enum CustomerStatus
{
    Lead,
    Active,
    Inactive,
}

public enum AddressKind
{
    Billing,
    Shipping,
    Other,
}

public enum NoteKind
{
    Note,
    Call,
    Meeting,
    Mail,
}

/// <summary>A customer of a tenant: a company or a person, with a number of its own (prefix and running number, per tenant).</summary>
public class Customer : TenantEntity
{
    public string Number { get; set; } = "";

    public CustomerKind Kind { get; set; } = CustomerKind.Company;

    public CustomerStatus Status { get; set; } = CustomerStatus.Active;

    public string Name { get; set; } = "";

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Website { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    /// <summary>Only for companies.</summary>
    public string? VatId { get; set; }

    /// <summary>Only when the setting "Kreditlimit" of the module is on.</summary>
    public decimal? CreditLimit { get; set; }

    /// <summary>Who looks after the customer (a user id of the platform; the name comes from the user directory).</summary>
    public long? OwnerUserId { get; set; }

    public List<string> Tags { get; set; } = [];

    public string? Remarks { get; set; }

    /// <summary>The values of the custom fields (JSON, see ICustomFields).</summary>
    public string? CustomValues { get; set; }

    /// <summary>The custom values as text (a column the database computes), for the search; never written.</summary>
    public string? CustomText { get; private set; }

    /// <summary>The parent company (a group of companies); never the company itself or one of its subsidiaries.</summary>
    public long? ParentId { get; set; }

    public Customer? Parent { get; set; }

    /// <summary>A key of the value list <c>crm.industry</c>.</summary>
    public string? Industry { get; set; }

    /// <summary>A key of the value list <c>crm.group</c> (prices per customer group).</summary>
    public string? Group { get; set; }

    public List<Contact> Contacts { get; set; } = [];

    public List<CustomerNote> Notes { get; set; } = [];

    public List<CustomerAddress> Addresses { get; set; } = [];
}

/// <summary>
/// A person of its own: one person can work for several companies (each link is a <see cref="Contact"/> with role, department and business
/// e-mail/phone there). The names of the links follow the person.
/// </summary>
public class Person : TenantEntity
{
    /// <summary>A key of the value list <c>crm.salutation</c>.</summary>
    public string? Salutation { get; set; }

    public string? Title { get; set; }

    public string FirstName { get; set; } = "";

    public string LastName { get; set; } = "";

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Mobile { get; set; }

    public DateOnly? BirthDate { get; set; }

    public string? Remarks { get; set; }

    public string? CustomValues { get; set; }

    /// <summary>The custom values as text (a column the database computes), for the search; never written.</summary>
    public string? CustomText { get; private set; }

    public List<Contact> Links { get; set; } = [];

    public string FullName => string.Join(' ', new[] { Title, FirstName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

/// <summary>A supplier that is the same company as a customer (a read model from the events of "suppliers").</summary>
public class SupplierRole : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long SupplierId { get; set; }

    /// <summary>The company in the CRM; null when the supplier names none (or was deleted).</summary>
    public long? CustomerId { get; set; }

    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public DateTime EventDate { get; set; }
}

/// <summary>A further address of a customer (billing, shipping, other); the address on the customer itself is the main one.</summary>
public class CustomerAddress : TenantEntity
{
    public long CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public AddressKind Kind { get; set; }

    /// <summary>An extra line: a department, a warehouse, "c/o …".</summary>
    public string? Name { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string City { get; set; } = "";

    public string? Country { get; set; }

    /// <summary>The one used by default for its kind.</summary>
    public bool IsDefault { get; set; }
}

/// <summary>
/// A person at a customer: the link of a <see cref="Person"/> to a company, with role, department and the business e-mail and phone there. The names are
/// copies of the person's (kept in step when the person changes), so that lists and the API v1 of contacts stay as they were.
/// </summary>
public class Contact : TenantEntity
{
    public long CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public long? PersonId { get; set; }

    public Person? Person { get; set; }

    public string? Department { get; set; }

    public string FirstName { get; set; } = "";

    public string LastName { get; set; } = "";

    public string? Position { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public bool IsPrimary { get; set; }

    public string FullName => string.Join(' ', new[] { FirstName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

/// <summary>An entry in the history of a customer: a note, a call, a meeting, a mail.</summary>
public class CustomerNote : TenantEntity
{
    public long CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public NoteKind Kind { get; set; } = NoteKind.Note;

    public DateTime OccurredDate { get; set; }

    public string Text { get; set; } = "";
}

/// <summary>A running number per tenant (customer numbers): taken with one atomic statement, so two people never get the same number.</summary>
public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the CRM: the schema <c>crm</c>, owned by this module alone.</summary>
public class CrmDbContext(DbContextOptions<CrmDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "crm";

    public override string Schema => SchemaName;

    protected override string Source => CrmModule.ModuleId;

    public DbSet<Customer> Customer => Set<Customer>();

    public DbSet<Contact> Contact => Set<Contact>();

    public DbSet<Person> Person => Set<Person>();

    public DbSet<CustomerAddress> CustomerAddress => Set<CustomerAddress>();

    public DbSet<SupplierRole> SupplierRole => Set<SupplierRole>();

    public DbSet<CustomerNote> CustomerNote => Set<CustomerNote>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Customer>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.Name });
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.Property(x => x.CustomText).HasComputedColumnSql("\"CustomValues\"::text", stored: true);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(60);
            e.Property(x => x.Website).HasMaxLength(300);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.VatId).HasMaxLength(30);
            e.HasIndex(x => x.ParentId);
            e.Property(x => x.Industry).HasMaxLength(60);
            e.Property(x => x.Group).HasMaxLength(60);
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<Person>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.LastName, x.FirstName });
            e.Ignore(x => x.FullName);
            e.Property(x => x.Salutation).HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(60);
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(60);
            e.Property(x => x.Mobile).HasMaxLength(60);
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.Property(x => x.CustomText).HasComputedColumnSql("\"CustomValues\"::text", stored: true);
        });
        b.Entity<SupplierRole>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.SupplierId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.CustomerId });
        });
        b.Entity<CustomerAddress>(e =>
        {
            e.HasIndex(x => x.CustomerId);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Street).HasMaxLength(200);
            e.Property(x => x.PostalCode).HasMaxLength(20);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.Country).HasMaxLength(2);
            e.HasOne(x => x.Customer).WithMany(x => x.Addresses).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Contact>(e =>
        {
            e.HasIndex(x => x.CustomerId);
            e.Ignore(x => x.FullName);
            e.HasOne(x => x.Customer).WithMany(x => x.Contacts).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.PersonId);
            e.Property(x => x.Department).HasMaxLength(100);
            e.HasOne(x => x.Person).WithMany(x => x.Links).HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<CustomerNote>(e =>
        {
            e.HasIndex(x => new { x.CustomerId, x.OccurredDate });
            e.HasOne(x => x.Customer).WithMany(x => x.Notes).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class CrmDesignFactory() : ModuleDesignTimeFactory<CrmDbContext>(CrmDbContext.SchemaName);
