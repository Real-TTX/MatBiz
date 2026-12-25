using MatBiz.Kernel.Texts;

namespace MatBiz.Tests.Architecture;

/// <summary>The modules of ARCHITECTURE sections 3 and 4: each stands on its own, has its place in MatBiz.Web and its texts.</summary>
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
    public void A_module_has_its_folders_and_no_pages() =>
        Expect.None(ArchitectureRules.ModuleFolders(Repo.ModuleProjects().Select(p => Path.GetDirectoryName(p)!)));

    [Fact]
    public void Every_area_and_api_folder_belongs_to_a_module() =>
        // tax: the notes and the names of the cases and rates are printed by the rules of the domain (V-03), the rest of its texts joined them (S-01)
        Expect.None(ArchitectureRules.AreaAndApiFolders(Repo.Web, [.. ArchitectureRules.ModulesOf(Layers.Modules).Select(m => m.Id)], [MatBiz.Contracts.Modules.ModuleIds.Tax]));

    [Fact]
    public void Every_module_id_is_in_ModuleIds_and_its_text_keys_exist()
    {
        var modules = ArchitectureRules.ModulesOf(Layers.Modules);
        Assert.Contains(modules, m => m.Id == "sample");
        Expect.None(ArchitectureRules.ModuleIdsAndTexts(
            modules,
            ArchitectureRules.TextEntries(Layers.All).Where(e => e.Language == BizLanguages.Default).Select(e => e.Key).ToHashSet(StringComparer.Ordinal)));
    }
}
