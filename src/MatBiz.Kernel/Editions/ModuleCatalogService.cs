using MatBiz.Contracts;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// The modules as the page "Module" shows them (K-06): every installed module with its state in the actor's company, what locks it (the
/// modules that are on and require it), what it requires, whether the company's industry recommends it and whether it has settings of the
/// company. Switching goes through <see cref="ModuleSwitchService"/> (K-05), with its right and its checks.
/// </summary>
public sealed class ModuleCatalogService
{
    private readonly IBizHost _host;
    private readonly IModules _modules;
    private readonly ModuleSwitchService _switches;
    private readonly EditionState _state;
    private readonly EditionCatalog _catalog;

    internal ModuleCatalogService(IBizHost host, IModules modules, ModuleSwitchService switches, EditionState state, EditionCatalog catalog)
    {
        _host = host;
        _modules = modules;
        _switches = switches;
        _state = state;
        _catalog = catalog;
    }

    /// <summary>Every installed module: the core modules, then the extensions, each in the order of the register.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<IReadOnlyList<ModuleCardDto>> ListAsync(CancellationToken ct = default)
    {
        var company = _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        var recommended = _catalog.Find(await _state.EditionOfAsync(company, ct))?.Modules.Recommended ?? [];
        var modules = await _switches.ListAsync(ct);
        return [.. modules.OrderBy(m => m.Tier).Select(m => Card(m, recommended.Contains(m.Id, StringComparer.Ordinal)))];
    }

    /// <summary>Switches <paramref name="id"/> on, with <paramref name="withRequirements"/> what it requires and is off.</summary>
    /// <exception cref="BizException">As <see cref="ModuleSwitchService.EnableAsync"/>.</exception>
    public async Task<ModuleCardDto> EnableAsync(string id, bool withRequirements, CancellationToken ct = default)
    {
        await _switches.EnableAsync(id, withRequirements, ct);
        return await CardAsync(id, ct);
    }

    /// <summary>Switches <paramref name="id"/> off; its data stay.</summary>
    /// <exception cref="BizException">As <see cref="ModuleSwitchService.DisableAsync"/>.</exception>
    public async Task<ModuleCardDto> DisableAsync(string id, CancellationToken ct = default)
    {
        await _switches.DisableAsync(id, ct);
        return await CardAsync(id, ct);
    }

    private async Task<ModuleCardDto> CardAsync(string id, CancellationToken ct) => (await ListAsync(ct)).Single(m => m.Id == id);

    private ModuleCardDto Card(ModuleDto module, bool recommended)
    {
        var manifest = _modules.Find(module.Id)!;
        var hasSettings = manifest.Of<SettingDefinition>().Any(d => d.Scope == SettingScope.Company && !d.IsState);
        return new ModuleCardDto(
            module.Id,
            module.Name,
            module.Description,
            module.Icon,
            module.Tier,
            module.Area,
            module.IsOn,
            [.. module.RequiredBy.Select(Name)],
            [.. module.Requires.Select(Name)],
            module.Missing,
            [.. module.Missing.Select(Name)],
            recommended,
            hasSettings);
    }

    private string Name(string id) =>
        _modules.Find(id) is { } module ? Text.In(_host.Actor.Language, module.Module.NameKey) : id;
}
