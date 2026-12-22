using MatBiz.Automation.Models;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Automation.Data;

/// <summary>The database of the module "Automatisierung", schema <c>automation</c>: rules, their runs and the steps of the runs.</summary>
internal sealed class AutomationDbContext(DbContextOptions<AutomationDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "automation";

    public override string Schema => SchemaName;

    public DbSet<Rule> Rule => Set<Rule>();

    public DbSet<RuleRun> RuleRun => Set<RuleRun>();

    public DbSet<RuleRunStep> RuleRunStep => Set<RuleRunStep>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Rule>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(Models.Rule.NameLength);
            e.Property(x => x.EventType).HasMaxLength(Models.Rule.EventTypeLength);
            e.Property(x => x.Conditions).HasColumnType("jsonb");
            e.Property(x => x.Actions).HasColumnType("jsonb");
            e.Property(x => x.SecretsProtected).HasMaxLength(8000);
            e.Property(x => x.LastError).HasMaxLength(Models.Rule.ErrorLength);
            e.Property(x => x.PausedReason).HasMaxLength(Models.Rule.ReasonLength);
            e.HasIndex(x => new { x.CompanyId, x.EventType });
        });

        modelBuilder.Entity<RuleRun>(e =>
        {
            e.HasIndex(x => new { x.RuleId, x.EventId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.StartedDate });
            e.HasIndex(x => new { x.CompanyId, x.EventType, x.StartedDate });
            e.Property(x => x.EventType).HasMaxLength(Models.RuleRun.TypeLength);
            e.Property(x => x.RecordType).HasMaxLength(Models.RuleRun.TypeLength);
            e.Property(x => x.Error).HasMaxLength(Models.Rule.ErrorLength);
            e.Property(x => x.Envelope).HasColumnType("jsonb");
            e.Property(x => x.Actions).HasColumnType("jsonb");
            e.Property(x => x.SecretsProtected).HasMaxLength(8000);
            e.HasOne<Rule>().WithMany().HasForeignKey(x => x.RuleId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Steps).WithOne().HasForeignKey(x => x.RuleRunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RuleRunStep>(e =>
        {
            e.HasIndex(x => new { x.RuleRunId, x.Position }).IsUnique();
            e.Property(x => x.ActionId).HasMaxLength(Models.RuleRunStep.ActionLength);
            e.Property(x => x.Result).HasMaxLength(Models.RuleRunStep.ResultLength);
            e.Property(x => x.Error).HasMaxLength(Models.Rule.ErrorLength);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Automation --startup-project
/// src/Modules/MatBiz.Automation --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class AutomationDesignTimeFactory : BizDesignTimeFactory<AutomationDbContext>;
