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

    public List<Contact> Contacts { get; set; } = [];

    public List<CustomerNote> Notes { get; set; } = [];
}

/// <summary>A contact person of a customer.</summary>
public class Contact : TenantEntity
{
    public long CustomerId { get; set; }

    public Customer? Customer { get; set; }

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
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(60);
            e.Property(x => x.Website).HasMaxLength(300);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.VatId).HasMaxLength(30);
        });
        b.Entity<Contact>(e =>
        {
            e.HasIndex(x => x.CustomerId);
            e.Ignore(x => x.FullName);
            e.HasOne(x => x.Customer).WithMany(x => x.Contacts).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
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
