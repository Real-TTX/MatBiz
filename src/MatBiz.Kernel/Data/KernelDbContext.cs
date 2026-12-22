using MatBiz.Kernel.Changes;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Data;

/// <summary>
/// The kernel's database, schema <c>kernel</c>. It takes its tables from the kernel's <c>IEntityTypeConfiguration</c>s: a later package of
/// the kernel puts one into its folder and leaves this file as it is. One context means one model snapshot
/// (<c>KernelDbContextModelSnapshot.cs</c>): when two packages of the kernel ran side by side, the one merged later makes its migration
/// anew (<c>dotnet ef migrations remove</c>, then <c>add</c>), never by hand.
/// </summary>
internal sealed class KernelDbContext(DbContextOptions<KernelDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    public override string Schema => KernelSchema;

    /// <summary>The change log.</summary>
    public DbSet<ChangeLog> ChangeLog => Set<ChangeLog>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(KernelDbContext).Assembly);

    /// <summary>An issued document never changes (V-04, <see cref="Documents.DocumentGuard"/>): checked before every save.</summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await Documents.DocumentGuard.CheckAsync(this, cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}

/// <summary>For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/MatBiz.Kernel --startup-project src/MatBiz.Kernel</c>.</summary>
internal sealed class KernelDesignTimeFactory : BizDesignTimeFactory<KernelDbContext>;
