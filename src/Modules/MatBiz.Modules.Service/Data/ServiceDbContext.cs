using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Service.Data;

public enum TicketKind
{
    Repair,
    Maintenance,
    Installation,
    Other,
}

public enum TicketPriority
{
    Low,
    Normal,
    High,
    Urgent,
}

public enum TicketStatus
{
    New,
    Scheduled,
    InProgress,
    Done,
    Billed,
    Cancelled,
}

public enum ItemKind
{
    Labor,
    Material,
}

/// <summary>A machine or installation at a customer: where it stands, since when, and how often it is serviced.</summary>
public class Equipment : TenantEntity
{
    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public string? SerialNumber { get; set; }

    /// <summary>The customer in the CRM (no foreign key: another module owns it) and its name.</summary>
    public long? CustomerId { get; set; }

    public string? CustomerName { get; set; }

    public string? Location { get; set; }

    public DateOnly? InstalledOn { get; set; }

    /// <summary>Months between two maintenances; null without a maintenance contract.</summary>
    public int? IntervalMonths { get; set; }

    public DateOnly? LastMaintenance { get; set; }

    public DateOnly? NextMaintenance { get; set; }

    public bool Active { get; set; } = true;

    public string? Notes { get; set; }

    public string? CustomValues { get; set; }
}

/// <summary>A service ticket: a repair, a maintenance or an installation for a customer, done by a technician, with the hours and material used.</summary>
public class Ticket : TenantEntity
{
    public string Number { get; set; } = "";

    public string Title { get; set; } = "";

    public TicketKind Kind { get; set; }

    public TicketPriority Priority { get; set; } = TicketPriority.Normal;

    public TicketStatus Status { get; set; }

    public long? CustomerId { get; set; }

    public string? CustomerName { get; set; }

    public long? EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public long? TechnicianUserId { get; set; }

    public DateOnly? ScheduledDate { get; set; }

    public DateOnly? DoneDate { get; set; }

    public string? Description { get; set; }

    /// <summary>What was done (required to complete the ticket).</summary>
    public string? Resolution { get; set; }

    public List<TicketItem> Items { get; set; } = [];

    public string? CustomValues { get; set; }
}

/// <summary>Hours or material on a ticket.</summary>
public class TicketItem : TenantEntity
{
    public long TicketId { get; set; }

    public Ticket? Ticket { get; set; }

    public ItemKind Kind { get; set; }

    public DateOnly WorkDate { get; set; }

    public string Description { get; set; } = "";

    public decimal Quantity { get; set; }

    public decimal UnitPrice { get; set; }

    public long? UserId { get; set; }
}

public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the service module: the schema <c>service</c>, owned by this module alone.</summary>
public class ServiceDbContext(DbContextOptions<ServiceDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "service";

    public override string Schema => SchemaName;

    protected override string Source => ServiceModule.ModuleId;

    public DbSet<Equipment> Equipment => Set<Equipment>();

    public DbSet<Ticket> Ticket => Set<Ticket>();

    public DbSet<TicketItem> TicketItem => Set<TicketItem>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Equipment>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.NextMaintenance });
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.SerialNumber).HasMaxLength(100);
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.Location).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(2000);
        });
        b.Entity<Ticket>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.Resolution).HasMaxLength(4000);
            e.HasOne(x => x.Equipment).WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<TicketItem>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.TicketId });
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.Quantity).HasColumnType("numeric(12,2)");
            e.Property(x => x.UnitPrice).HasColumnType("numeric(12,2)");
            e.HasOne(x => x.Ticket).WithMany(t => t.Items).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class ServiceDesignFactory() : ModuleDesignTimeFactory<ServiceDbContext>(ServiceDbContext.SchemaName);
