namespace MatBiz.Tests.Architecture;

/// <summary>The layers of ARCHITECTURE section 3: who may reference whom, read from the assemblies and from the project files.</summary>
public sealed class LayerTests
{
    /// <summary>The pure domain packages MatBiz.Domain may use (rules without files, clock, database or reflection).</summary>
    private static readonly string[] PureDomainPackages = ["MatBill.Domain"];

    /// <summary>
    /// Assemblies or types (<c>Namespace.Type</c>) of EF Core, Npgsql or a module's data the host may use after all. Each entry gets a
    /// comment why. Empty.
    /// </summary>
    private static readonly string[] HostDataExceptions = [];

    [Fact]
    public void Domain_references_only_pure_domain_packages() =>
        Expect.None(ArchitectureRules.DomainReferences(Layers.Domain, Project("MatBiz.Domain"), PureDomainPackages));

    [Fact]
    public void Contracts_reference_only_the_domain() =>
        Expect.None(ArchitectureRules.ContractsReferences(Layers.Contracts, Project("MatBiz.Contracts"), PureDomainPackages));

    [Fact]
    public void Kernel_and_modules_know_no_web()
    {
        string[] projects = [Project("MatBiz.Kernel"), Path.Combine(Repo.Modules, "Directory.Build.props"), .. Repo.ModuleProjects()];
        Expect.None(ArchitectureRules.WebBelowThePages(Layers.KernelAndModules, projects)
            .Concat(ArchitectureRules.RequestInSource([Repo.Kernel, Repo.Modules])));
    }

    [Fact]
    public void Web_uses_no_ef_core_and_no_data() =>
        Expect.None(ArchitectureRules.DataReferences(Layers.Web, [])
            .Concat(ArchitectureRules.DataReferences(Layers.Host, HostDataExceptions)));

    [Fact]
    public void Nobody_opens_internals_for_the_web() =>
        Expect.None(ArchitectureRules.InternalsOpenedToOthers(Layers.KernelAndModules));

    [Fact]
    public void The_layers_are_found()
    {
        Assert.True(File.Exists(Path.Combine(Repo.Root, "MatBiz.slnx")));
        Assert.Contains(Layers.Modules, m => Layers.Name(m) == "MatBiz.Sample");
        Assert.DoesNotContain(Layers.Modules, m => Layers.Fixed.Contains(m) || Layers.Name(m).EndsWith(".Tests", StringComparison.Ordinal));

        // every module project is built into the tests (they reference src/Modules/**/*.csproj), so no rule misses one
        Assert.Equal(
            Repo.ModuleProjects().Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal),
            Layers.Modules.Select(Layers.Name).Order(StringComparer.Ordinal));
    }

    private static string Project(string name) => Path.Combine(Repo.Src, name, name + ".csproj");
}
