using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Hr.Data;

public enum AbsenceKind
{
    Vacation,
    Sick,
    Other,
}

public enum AbsenceStatus
{
    Requested,
    Approved,
    Rejected,
}

/// <summary>An employee: the contract figures (hours per week, vacation days per year) and, optionally, the user account to clock in with.</summary>
public class Employee : TenantEntity
{
    public string PersonnelNumber { get; set; } = "";

    public string FirstName { get; set; } = "";

    public string LastName { get; set; } = "";

    public string FullName => $"{FirstName} {LastName}".Trim();

    /// <summary>The user account of the employee (to clock in and to request absences).</summary>
    public long? UserId { get; set; }

    public string? Email { get; set; }

    public string? Position { get; set; }

    public string? Department { get; set; }

    public string? CustomValues { get; set; }

    public DateOnly? EntryDate { get; set; }

    public DateOnly? ExitDate { get; set; }

    public decimal WeeklyHours { get; set; } = 40m;

    public int VacationDays { get; set; } = 30;
}

/// <summary>A piece of working time: when somebody came, when they went, how long the break was.</summary>
public class WorkSession : TenantEntity
{
    public long EmployeeId { get; set; }

    public Employee? Employee { get; set; }

    public DateOnly WorkDate { get; set; }

    public TimeOnly Start { get; set; }

    /// <summary>Null while the person is still at work.</summary>
    public TimeOnly? End { get; set; }

    public int BreakMinutes { get; set; }

    public string? Note { get; set; }
}

/// <summary>Vacation, sick leave or another absence over whole days; vacation and other absences are approved.</summary>
public class Absence : TenantEntity
{
    public long EmployeeId { get; set; }

    public Employee? Employee { get; set; }

    public AbsenceKind Kind { get; set; }

    public DateOnly FromDate { get; set; }

    public DateOnly ToDate { get; set; }

    /// <summary>Working days (Monday to Friday) in the range.</summary>
    public decimal Days { get; set; }

    public AbsenceStatus Status { get; set; }

    public string? Note { get; set; }

    public long? DecidedByUserId { get; set; }
}

public class NumberSequence : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public long NextValue { get; set; } = 1;
}

/// <summary>The database of the HR module: the schema <c>hr</c>, owned by this module alone.</summary>
public class HrDbContext(DbContextOptions<HrDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "hr";

    public override string Schema => SchemaName;

    protected override string Source => HrModule.ModuleId;

    public DbSet<Employee> Employee => Set<Employee>();

    public DbSet<WorkSession> WorkSession => Set<WorkSession>();

    public DbSet<Absence> Absence => Set<Absence>();

    public DbSet<NumberSequence> NumberSequence => Set<NumberSequence>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Employee>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.PersonnelNumber }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique().HasFilter("\"UserId\" IS NOT NULL AND \"UpdateState\" <> 0");
            e.Ignore(x => x.FullName);
            e.Property(x => x.PersonnelNumber).HasMaxLength(20);
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.WeeklyHours).HasColumnType("numeric(5,2)");
        });
        b.Entity<WorkSession>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.EmployeeId, x.WorkDate });
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Absence>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.EmployeeId, x.FromDate });
            e.Property(x => x.Days).HasColumnType("numeric(5,1)");
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<NumberSequence>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class HrDesignFactory() : ModuleDesignTimeFactory<HrDbContext>(HrDbContext.SchemaName);
