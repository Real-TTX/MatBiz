namespace MatBiz.Tests.Architecture;

/// <summary>The layers of ARCHITECTURE section 3: who may reference whom, read from the assemblies and from the project files.</summary>
public sealed class LayerTests
{
    /// <summary>The pure domain packages MatBiz.Domain may use (rules without files, clock, database or reflection).</summary>
    private static readonly string[] PureDomainPackages = ["MatBill.Domain"];

    /// <summary>
    /// The namespaces of the host whose types may use EF Core, Npgsql and the data of MatBiz after all (and, for a <c>*.Models</c> entry, the
    /// namespace it belongs to: its business part). Each entry gets a comment why.
    /// </summary>
    private static readonly string[] HostDataExceptions =
    [
        // K-03: the accounts belong to the host, not to the kernel (ARCHITECTURE 3: in MatCloud the person comes from there, and MatBiz.Web knows
        // only IAccounts). Their database is the host's own HostDbContext (schema host; K-16 and K-19 add their tables to it).
        "MatBiz.Host.Data",

        // K-03: the entities of the accounts; with them their services in MatBiz.Host.Accounts (AccountService, SignInService …), the host's
        // business part. Pages, the shell and the platform's copy still use no data.
        "MatBiz.Host.Accounts.Models",

        // K-19: the targets, plans and runs of the backup live in the host's database (a backup belongs to the installation, not to a company);
        // with them their services in MatBiz.Host.Backup, which also read and write every schema with Npgsql (binary COPY, DatabaseArchive). The
        // pages under /Settings/Backup use only IBackups, IBackupTargets and IBackupPlans and the DTOs of MatBiz.Contracts.Backup.
        "MatBiz.Host.Backup.Models",
        // K-16: the devices of the client API belong to a person, so to the host's accounts (schema host); with them their service in
        // MatBiz.Host.Devices (DeviceService behind IDevices). The pages and the scheme of the key (Devices/Web) use the service only.
        "MatBiz.Host.Devices.Models",
    ];

    [Fact]
    public void Domain_references_only_pure_domain_packages() =>
        Expect.None(ArchitectureRules.DomainReferences(Layers.Domain, Project("MatBiz.Domain"), PureDomainPackages));

    /// <summary>
    /// The description of the client API knows a type by its name alone: of two with the same name one replaces the other without a word, and a client
    /// made from it loses fields (W-03).
    /// </summary>
    [Fact]
    public void Every_type_of_the_contracts_has_a_name_of_its_own() =>
        Expect.None([.. Layers.Contracts.GetExportedTypes().Where(t => !t.IsNested).GroupBy(t => t.Name).Where(g => g.Count() > 1).Select(g => string.Join(" and ", g.Select(t => t.FullName)))]);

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
            .Concat(ArchitectureRules.DataUse(Layers.Host.GetTypes(), HostDataExceptions)));

    [Fact]
    public void Rendering_references_no_matbiz_project_and_neither_the_web_nor_the_modules_reference_it()
    {
        Expect.None(ArchitectureRules.RenderingReferences(
            Layers.Rendering,
            Project("MatBiz.Rendering"),
            Layers.Web,
            [Project("MatBiz.Web"), .. Repo.ModuleProjects()]));
        Assert.Contains(Layers.Kernel.GetReferencedAssemblies(), a => a.Name == ArchitectureRules.RenderingName);
        Assert.DoesNotContain(Layers.Modules, m => Layers.Name(m) == ArchitectureRules.RenderingName);

        // the words of the stationery in the contracts are those of the paper
        Assert.Equal(MatBiz.Rendering.DocumentDesigns.All, MatBiz.Contracts.Documents.StationeryChoices.Designs);
        Assert.Equal(MatBiz.Rendering.DocumentLayouts.All, MatBiz.Contracts.Documents.StationeryChoices.Layouts);
        Assert.Equal(MatBiz.Rendering.DocumentLogoSizes.All, MatBiz.Contracts.Documents.StationeryChoices.LogoSizes);
        Assert.Equal(MatBiz.Rendering.DocumentFooter.MaxColumns, MatBiz.Contracts.Documents.StationeryChoices.MaxFooterColumns);
    }

    [Fact]
    public void Only_the_kernel_writes_e_invoices()
    {
        Expect.None(ArchitectureRules.EInvoiceWriterCallers(Layers.All, Layers.Kernel));
        Assert.Contains(Layers.Kernel.GetTypes(), t => t.Name == "EInvoiceIssueStep");
        Assert.Equal(ArchitectureRules.EInvoiceWriterName, typeof(MatBiz.Rendering.EInvoicing.EInvoiceWriter).FullName);
    }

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
