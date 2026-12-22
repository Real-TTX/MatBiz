using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Rights;

/// <summary>
/// The rights there are in a company (K-04): those of the kernel (always) and those of the modules that are on there (<see cref="IModules.RightsOf"/>).
/// A right of a module that is off is gone everywhere: in the matrix, in roles, in the rights of a person and of a key.
/// </summary>
public interface IRightCatalog
{
    /// <summary>The rights of <paramref name="companyId"/> by module (the kernel first), labelled in the language of the actor.</summary>
    IReadOnlyList<RightGroupDto> For(long? companyId);

    /// <summary>The keys of the rights of <paramref name="companyId"/>.</summary>
    IReadOnlySet<string> KeysOf(long? companyId);

    /// <summary>Whether a right of this key is declared by the kernel or an installed module (on or off).</summary>
    bool Exists(string key);
}

/// <summary><see cref="IRightCatalog"/> over the register of the modules.</summary>
internal sealed class RightCatalog(IModules modules, IBizHost host) : IRightCatalog
{
    public IReadOnlyList<RightGroupDto> For(long? companyId)
    {
        var language = host.Actor.Language;
        var definitions = modules.RightsOf(companyId);
        var order = new[] { modules.Kernel }.Concat(modules.On(companyId)).Select((m, i) => (m.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        return [.. definitions
            .GroupBy(d => d.ModuleId, StringComparer.Ordinal)
            .OrderBy(g => order.GetValueOrDefault(g.Key, int.MaxValue))
            .Select(g => new RightGroupDto(
                g.Key,
                Text.In(language, (modules.Find(g.Key) ?? modules.Kernel).Module.NameKey),
                [.. g.Select(d => ToDto(d, language))]))];
    }

    public IReadOnlySet<string> KeysOf(long? companyId) => modules.RightsOf(companyId).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);

    public bool Exists(string key) => modules.AllContributions<RightDefinition>().Any(r => r.Key == key);

    internal static RightDto ToDto(RightDefinition definition, string language) => new(
        definition.Key,
        Text.In(language, definition.LabelKey),
        definition.HintKey is { } hint ? Text.In(language, hint) : null,
        definition.Level);
}
