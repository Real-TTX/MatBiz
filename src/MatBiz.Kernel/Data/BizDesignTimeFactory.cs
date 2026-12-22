using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MatBiz.Kernel.Data;

/// <summary>
/// Lets <c>dotnet ef</c> make a context without starting MatBiz: nobody acts, nothing is audited, no prefix
/// (<see cref="BizDbDependencies.DesignTime"/>); the context names its schema itself. A module adds one line in its <c>Data/</c>:
/// <c>internal sealed class SampleDesignTimeFactory : BizDesignTimeFactory&lt;SampleDbContext&gt;;</c>
/// </summary>
/// <typeparam name="TContext">The context; it takes <c>DbContextOptions&lt;TContext&gt;</c> and <see cref="BizDbDependencies"/>.</typeparam>
public abstract class BizDesignTimeFactory<TContext> : IDesignTimeDbContextFactory<TContext>
    where TContext : BizDbContext
{
    public TContext CreateDbContext(string[] args) =>
        (TContext)Activator.CreateInstance(typeof(TContext), new DbContextOptionsBuilder<TContext>().Options, BizDbDependencies.DesignTime)!;
}
