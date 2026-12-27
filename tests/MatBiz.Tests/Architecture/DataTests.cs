namespace MatBiz.Tests.Architecture;

/// <summary>The data stay inside their module (ARCHITECTURE section 3): internal contexts and entities, services that speak DTOs and take the host.</summary>
public sealed class DataTests
{
    /// <summary>
    /// Types (full names) of the kernel and the modules that may be public although they are a DbContext, a migration, an entity of a
    /// DbSet or live in <c>*.Data</c>/<c>*.Models</c>. Each entry gets a comment why.
    /// </summary>
    private static readonly string[] PublicDataExceptions =
    [
        // K-01: the base of every module's context (ARCHITECTURE 5.1); a module in another assembly derives from it, so it must be public.
        // Its own data (the outbox) stays internal.
        "MatBiz.Kernel.Data.BizDbContext",

        // K-01: the base classes and markers of the entities (ARCHITECTURE 5.1); every module's internal entity derives from or carries them.
        "MatBiz.Kernel.Data.BizEntity",
        "MatBiz.Kernel.Data.CompanyEntity",
        "MatBiz.Kernel.Data.ICompanyOwned",
        "MatBiz.Kernel.Data.ISoftDeletable",
        "MatBiz.Kernel.Data.INotAudited",
        "MatBiz.Kernel.Data.INotInChangeLog",
        "MatBiz.Kernel.Data.NoAuditAttribute",
        "MatBiz.Kernel.Data.AuditRightAttribute",
        "MatBiz.Kernel.Data.RecordTypeAttribute",
        "MatBiz.Kernel.Data.UpdateState",

        // K-01: what a module hands to BizDbContext.LogChangeAsync after raw SQL.
        "MatBiz.Kernel.Data.ChangeKind",

        // K-01: what a module's context takes besides its options, the factory for dotnet ef it derives from and the registration it calls
        // (AddBizDbContext); all of them belong to the module SDK's data part.
        "MatBiz.Kernel.Data.BizDbDependencies",
        "MatBiz.Kernel.Data.BizDesignTimeFactory`1",
        "MatBiz.Kernel.Data.BizDataServices",

        // S-03: holds the month of a booking inside the transaction of the module that books; part of the module SDK's data part like LockAllAsync.
        "MatBiz.Kernel.Data.PeriodGuard",
    ];

    /// <summary>Services (full names) whose public members may use a queryable, EF Core or data types. Each entry gets a comment why.</summary>
    private static readonly string[] LeakingServiceExceptions =
    [
        // K-01: the base class and the marker of soft-deletable entities (public, see above) carry UpdateState of MatBiz.Kernel.Data; they
        // are no services, but every public type of the kernel is checked as one.
        "MatBiz.Kernel.Data.CompanyEntity",
        "MatBiz.Kernel.Data.ISoftDeletable",

        // K-01: the members of the enums UpdateState and ChangeKind are of their own type (public, see above).
        "MatBiz.Kernel.Data.UpdateState",
        "MatBiz.Kernel.Data.ChangeKind",

        // K-01: BizDbDependencies.DesignTime, the dependencies of dotnet ef, is of its own type (public, see above).
        "MatBiz.Kernel.Data.BizDbDependencies",

        // K-08: INumbers.NextAsync takes the caller's context (as the public base BizDbContext) to take the number on its connection and in
        // its transaction (ARCHITECTURE 5.2): a failed save gives the number back. Nothing of the context comes out.
        "MatBiz.Kernel.Numbers.INumbers",

        // S-03: PeriodGuard takes the caller's context for the same reason: the month is held on its connection until its transaction ends.
        "MatBiz.Kernel.Data.PeriodGuard",

        // K-10: the filters of custom fields in the database (jsonb @>) and the mapping of their column: no services, but the module SDK's
        // part for a module's Data/ and Business/, which apply them to their own queries and models (ARCHITECTURE 5.1).
        "MatBiz.Kernel.Fields.CustomFieldQuery",
        "MatBiz.Kernel.Fields.CustomValuesModel",

        // K-12: the list toolkit (ARCHITECTURE 3, "kein IQueryable aus einem Dienst"): no services, but the module SDK's part a module's
        // Business/ runs its own queries with (search, filters, sorts, the page); what leaves the module is a PageResult of DTOs.
        "MatBiz.Kernel.Lists.ListSpec`1",
        "MatBiz.Kernel.Lists.FilterSpec`1",
        "MatBiz.Kernel.Lists.SortSpec`1",
        "MatBiz.Kernel.Lists.ListRunner",
    ];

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

    /// <summary>The query filter <c>Company</c> stays on in every module: whoever works across companies does so company by company (<c>IBizHost.RunAs</c>).</summary>
    [Fact]
    public void No_module_switches_the_company_filter_off() =>
        Expect.None(ArchitectureRules.CompanyFilterSwitchedOff(Repo.SourceFiles(Repo.Modules, ".cs")));
}
