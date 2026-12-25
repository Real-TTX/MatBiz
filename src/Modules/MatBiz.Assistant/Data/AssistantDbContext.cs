using MatBiz.Assistant.Models;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Assistant.Data;

/// <summary>The database of the module, schema <c>assistant</c>: the suggestions.</summary>
internal sealed class AssistantDbContext(DbContextOptions<AssistantDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "assistant";

    public override string Schema => SchemaName;

    public DbSet<Proposal> Proposal => Set<Proposal>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Proposal>(e =>
    {
        // the daily limit, and the history newest first
        e.HasIndex(x => new { x.CompanyId, x.PersonId, x.Day });
        e.HasIndex(x => new { x.CompanyId, x.CreateDate });
        e.Property(x => x.TargetType).HasMaxLength(Models.Proposal.TypeLength);
        e.Property(x => x.Model).HasMaxLength(Models.Proposal.ModelLength);
        e.Property(x => x.InputHash).HasMaxLength(64);
        e.Property(x => x.Result).HasColumnType("jsonb");
    });
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Assistant --startup-project src/Modules/MatBiz.Assistant
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class AssistantDesignTimeFactory : BizDesignTimeFactory<AssistantDbContext>;
