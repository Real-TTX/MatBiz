using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Reporting.Data;

public enum FactKind
{
    /// <summary>Net revenue of an issued invoice (a credit note is negative).</summary>
    Revenue,
    /// <summary>Net value of a confirmed sales order.</summary>
    OrderIntake,
    /// <summary>A payment that came in.</summary>
    Payment,
}

/// <summary>One number for the reports, from one event: what, when, for whom, how much. The fact table of the module (a star with one dimension).</summary>
public class Fact : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public FactKind Kind { get; set; }

    public DateOnly FactDate { get; set; }

    public long? CustomerId { get; set; }

    public string CustomerName { get; set; } = "";

    public decimal Amount { get; set; }

    /// <summary>The document (invoice number, order number).</summary>
    public string? Reference { get; set; }

    /// <summary>The event it came from: an event delivered twice counts once.</summary>
    public Guid EventId { get; set; }
}

/// <summary>The database of the reporting module: the schema <c>reporting</c>, owned by this module alone.</summary>
public class ReportingDbContext(DbContextOptions<ReportingDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "reporting";

    public override string Schema => SchemaName;

    protected override string Source => ReportingModule.ModuleId;

    public DbSet<Fact> Fact => Set<Fact>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Fact>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.EventId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Kind, x.FactDate });
            e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.Reference).HasMaxLength(100);
        });
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class ReportingDesignFactory() : ModuleDesignTimeFactory<ReportingDbContext>(ReportingDbContext.SchemaName);
