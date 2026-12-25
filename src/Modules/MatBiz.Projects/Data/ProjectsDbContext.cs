using MatBiz.Contracts.Projects;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Projects.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Projects.Data;

/// <summary>The database of the module, schema <c>projects</c>: the projects, their milestones, the hours, the runs that billed them and the stopwatches.</summary>
internal sealed class ProjectsDbContext(DbContextOptions<ProjectsDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "projects";

    /// <summary>The index that lets a project have one draft.</summary>
    public const string DraftIndex = "IX_BillingRun_Draft";

    /// <summary>The index that lets a person have one stopwatch.</summary>
    public const string TimerIndex = "IX_RunningTimer_Person";

    private const string Alive = "\"UpdateState\" <> 0";

    public override string Schema => SchemaName;

    public DbSet<Project> Project => Set<Project>();

    public DbSet<Milestone> Milestone => Set<Milestone>();

    public DbSet<TimeEntry> TimeEntry => Set<TimeEntry>();

    public DbSet<BillingRun> BillingRun => Set<BillingRun>();

    public DbSet<RunningTimer> RunningTimer => Set<RunningTimer>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(e =>
        {
            e.HasCustomValues(filterable: true);
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter(Alive);
            e.HasIndex(x => new { x.CompanyId, x.ContactAppId });
            e.Property(x => x.Number).HasMaxLength(Models.Project.NumberLength);
            e.Property(x => x.Name).HasMaxLength(Models.Project.NameLength);
            e.Property(x => x.ContactName).HasMaxLength(500);
            e.Property(x => x.Description).HasMaxLength(Models.Project.TextLength);
            e.Property(x => x.BudgetHours).HasColumnType("numeric(10,2)");
            e.Property(x => x.BudgetAmount).HasColumnType("numeric(18,2)");
            e.Property(x => x.HourlyRate).HasColumnType("numeric(10,2)");
        });
        modelBuilder.Entity<Milestone>(e =>
        {
            e.HasOne(x => x.Project).WithMany(x => x.Milestones).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(Models.Project.NameLength);
        });
        modelBuilder.Entity<TimeEntry>(e =>
        {
            e.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.BillingRun).WithMany().HasForeignKey(x => x.BillingRunId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.PersonId, x.WorkDate });
            e.HasIndex(x => new { x.CompanyId, x.WorkDate });
            e.HasIndex(x => new { x.ProjectId, x.WorkDate });
            e.Property(x => x.PersonName).HasMaxLength(Models.TimeEntry.NameLength);
            e.Property(x => x.Description).HasMaxLength(Models.TimeEntry.DescriptionLength);
            e.Property(x => x.Hours).HasColumnType("numeric(6,2)");
        });
        modelBuilder.Entity<BillingRun>(e =>
        {
            e.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);

            // one draft per project: two people who bill at once get the same one
            e.HasIndex(x => x.ProjectId).IsUnique().HasDatabaseName(DraftIndex).HasFilter($"\"Status\" = '{nameof(BillingRunStatus.Drafted)}' AND {Alive}");
            e.HasIndex(x => new { x.CompanyId, x.DocumentAppId });
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.DocumentNumber).HasMaxLength(Models.BillingRun.NumberLength);
            e.Property(x => x.Hours).HasColumnType("numeric(10,2)");
            e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
        });
        modelBuilder.Entity<RunningTimer>(e =>
        {
            e.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.PersonId }).IsUnique().HasDatabaseName(TimerIndex).HasFilter(Alive);
            e.Property(x => x.Description).HasMaxLength(Models.TimeEntry.DescriptionLength);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Projects --startup-project src/Modules/MatBiz.Projects
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class ProjectsDesignTimeFactory : BizDesignTimeFactory<ProjectsDbContext>;
