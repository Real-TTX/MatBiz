namespace MatBiz.Tests.Architecture;

/// <summary>The data stay inside their module (ARCHITECTURE section 3): internal contexts and entities, services that speak DTOs and take the host.</summary>
public sealed class DataTests
{
    /// <summary>
    /// Types (full names) of the kernel and the modules that may be public although they are a DbContext, a migration, an entity of a
    /// DbSet or live in <c>*.Data</c>/<c>*.Models</c>. Each entry gets a comment why (K-01: <c>BizDbContext</c> and the base classes of the
    /// entities). Empty.
    /// </summary>
    private static readonly string[] PublicDataExceptions = [];

    /// <summary>Services (full names) whose public members may use a queryable, EF Core or data types. Each entry gets a comment why. Empty.</summary>
    private static readonly string[] LeakingServiceExceptions = [];

    /// <summary>Services (full names) whose constructors may take something from outside MatBiz and the framework. Each entry gets a comment why. Empty.</summary>
    private static readonly string[] ServiceDependencyExceptions = [];

    [Fact]
    public void DbContexts_entities_and_migrations_are_internal() =>
        Expect.None(ArchitectureRules.PublicDataTypes(ArchitectureRules.TypesOf(Layers.KernelAndModules), PublicDataExceptions));

    [Fact]
    public void Services_return_no_queryable_and_no_entities() =>
        Expect.None(ArchitectureRules.LeakingServiceMembers(ArchitectureRules.Services(Layers.Modules, Layers.Kernel), LeakingServiceExceptions));

    [Fact]
    public void Services_take_the_host_not_the_request() =>
        Expect.None(ArchitectureRules.ServiceDependencies(ArchitectureRules.Services(Layers.Modules, Layers.Kernel), ServiceDependencyExceptions));

    [Fact]
    public void The_services_are_found() =>
        Assert.Contains(ArchitectureRules.Services(Layers.Modules, Layers.Kernel), t => t.FullName == "MatBiz.Sample.Business.SampleService");
}
