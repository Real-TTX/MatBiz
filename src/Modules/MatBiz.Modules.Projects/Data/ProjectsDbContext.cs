using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Projects.Data;

public enum ProjectStatus
{
    Planned,
    Active,
    OnHold,
    Completed,
    Cancelled,
}

/// <summary>A project: for whom, until when, with which budget (hours and money), led by whom.</summary>
public class Project : TenantEntity
{
    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public ProjectStatus Status { get; set; } = ProjectStatus.Planned;

    /// <summary>The customer in the CRM (no foreign key: another module owns it) and its name when the project was made.</summary>
    public long? CustomerId { get; set; }

    public string? CustomerName { get; set; }

    public long? ManagerUserId { get; set; }

    public DateOnly? StartDate { get; set; }

    public DateOnly? EndDate { get; set; }

    public decimal? BudgetHours { get; set; }

    public decimal? BudgetAmount { get; set; }

    /// <summary>The rate of an hour, for the value of the hours booked.</summary>
    public decimal? HourlyRate { get; set; }

    public string? CustomValues { get; set; }

    public string? Description { get; set; }

    public List<Milestone> Milestones { get; set; } = [];

    public List<TimeEntry> TimeEntries { get; set; } = [];
}

public class Milestone : TenantEntity
{
    public long ProjectId { get; set; }

    public Project? Project { get; set; }

    public string Name { get; set; } = "";

    public DateOnly? DueDate { get; set; }

    public DateTime? DoneDate { get; set; }
}

/// <summary>Hours somebody worked on a project.</summary>
public class TimeEntry : TenantEntity
{
    public long ProjectId { get; set; }

    public Project? Project { get; set; }

    public long UserId { get; set; }

    public DateOnly WorkDate { get; set; }

    public decimal Hours { get; set; }

    public string? Description { get; set; }

    public bool Billable { get; set; } = true;
}

public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the project module: the schema <c>projects</c>, owned by this module alone.</summary>
public class ProjectsDbContext(DbContextOptions<ProjectsDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "projects";

    public override string Schema => SchemaName;

    protected override string Source => ProjectsModule.ModuleId;

    public DbSet<Project> Project => Set<Project>();

    public DbSet<Milestone> Milestone => Set<Milestone>();

    public DbSet<TimeEntry> TimeEntry => Set<TimeEntry>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Project>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.BudgetHours).HasColumnType("numeric(10,2)");
            e.Property(x => x.BudgetAmount).HasColumnType("numeric(18,2)");
            e.Property(x => x.HourlyRate).HasColumnType("numeric(10,2)");
        });
        b.Entity<Milestone>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasOne(x => x.Project).WithMany(x => x.Milestones).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<TimeEntry>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.UserId, x.WorkDate });
            e.Property(x => x.Hours).HasColumnType("numeric(6,2)");
            e.Property(x => x.Description).HasMaxLength(500);
            e.HasOne(x => x.Project).WithMany(x => x.TimeEntries).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class ProjectsDesignFactory() : ModuleDesignTimeFactory<ProjectsDbContext>(ProjectsDbContext.SchemaName);
