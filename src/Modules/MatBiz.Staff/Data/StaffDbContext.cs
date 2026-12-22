using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Staff.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Staff.Data;

/// <summary>The database of the module "Personal", schema <c>staff</c>, owned by this module alone.</summary>
internal sealed class StaffDbContext(DbContextOptions<StaffDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "staff";

    /// <summary>The unique index of the open piece of working time of a person (at most one).</summary>
    public const string OpenSessionIndex = "IX_WorkSession_EmployeeId_Open";

    public override string Schema => SchemaName;

    public DbSet<Employee> Employee => Set<Employee>();

    public DbSet<WorkSession> WorkSession => Set<WorkSession>();

    public DbSet<Absence> Absence => Set<Absence>();

    public DbSet<Holiday> Holiday => Set<Holiday>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Employee>(e =>
        {
            e.HasCustomValues(filterable: true);
            e.Ignore(x => x.FullName);
            e.HasIndex(x => new { x.CompanyId, x.PersonnelNumber }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.CompanyId, x.PersonId }).IsUnique().HasFilter("\"PersonId\" IS NOT NULL AND \"UpdateState\" <> 0");
            e.HasIndex(x => new { x.CompanyId, x.LastName, x.FirstName });
            e.Property(x => x.PersonnelNumber).HasMaxLength(Models.Employee.NumberLength);
            e.Property(x => x.FirstName).HasMaxLength(Models.Employee.NameLength);
            e.Property(x => x.LastName).HasMaxLength(Models.Employee.NameLength);
            e.Property(x => x.Email).HasMaxLength(Models.Employee.EmailLength);
            e.Property(x => x.Position).HasMaxLength(Models.Employee.TextLength);
            e.Property(x => x.Department).HasMaxLength(Models.Employee.TextLength);
            e.Property(x => x.Workdays).HasMaxLength(Models.Employee.WorkdaysLength);
            e.Property(x => x.WeeklyHours).HasColumnType("numeric(5,2)");
        });
        modelBuilder.Entity<WorkSession>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.WorkDate });
            e.HasIndex(x => x.EmployeeId).IsUnique().HasDatabaseName(OpenSessionIndex).HasFilter("\"End\" IS NULL AND \"UpdateState\" <> 0");
            e.Property(x => x.Note).HasMaxLength(Models.WorkSession.NoteLength);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Absence>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.FromDate });
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.Property(x => x.Days).HasColumnType("numeric(5,1)");
            e.Property(x => x.Note).HasMaxLength(Models.Absence.NoteLength);
            e.Property(x => x.DecisionNote).HasMaxLength(Models.Absence.NoteLength);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Holiday>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Date }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Name).HasMaxLength(Models.Holiday.NameLength);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Staff --startup-project src/Modules/MatBiz.Staff
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class StaffDesignTimeFactory : BizDesignTimeFactory<StaffDbContext>;
