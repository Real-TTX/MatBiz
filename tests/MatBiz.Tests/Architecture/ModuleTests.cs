namespace MatBiz.Tests.Architecture;

/// <summary>The modules of ARCHITECTURE sections 3 and 4.3: each stands on its own and has its place in MatBiz.Web.</summary>
public sealed class ModuleTests
{
    [Fact]
    public void No_module_references_another_module() =>
        Expect.None(ArchitectureRules.ModuleReferences(
            Layers.Modules,
            Repo.ModuleProjects(),
            Layers.Kernel,
            Path.Combine(Repo.Kernel, "MatBiz.Kernel.csproj")));

    [Fact]
    public void A_module_has_the_three_folders_and_no_pages() =>
        Expect.None(ArchitectureRules.ModuleFolders(Repo.ModuleProjects().Select(p => Path.GetDirectoryName(p)!)));

    // Until K-05 brings IBizModule.Id, the id of a module is the end of its name in lower case (MatBiz.Sample → sample); K-05 compares with
    // the id instead.
    [Fact]
    public void Every_area_and_api_folder_belongs_to_a_module() =>
        Expect.None(ArchitectureRules.AreaAndApiFolders(Repo.Web, [.. Layers.Modules.Select(m => ArchitectureRules.ModuleId(Layers.Name(m)))]));
}
