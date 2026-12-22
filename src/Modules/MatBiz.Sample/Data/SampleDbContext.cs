using MatBiz.Kernel.Data;
using MatBiz.Sample.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Sample.Data;

/// <summary>The database of the sample module, schema <c>sample</c>: what every module's context looks like.</summary>
internal sealed class SampleDbContext(DbContextOptions<SampleDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "sample";

    public override string Schema => SchemaName;

    public DbSet<Note> Note => Set<Note>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Note>(e => e.Property(x => x.Title).HasMaxLength(Models.Note.TitleLength));
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Sample --startup-project src/Modules/MatBiz.Sample
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class SampleDesignTimeFactory : BizDesignTimeFactory<SampleDbContext>;
