using MatBiz.Contracts.Modules;

namespace MatBiz.Kernel.Modules;

/// <summary>A module and what it declared (<see cref="IBizModule.Describe"/>).</summary>
public sealed class ModuleManifest
{
    private ModuleManifest(IBizModule module, IReadOnlyList<object> contributions)
    {
        Module = module;
        Contributions = contributions;
    }

    /// <summary>The module.</summary>
    public IBizModule Module { get; }

    /// <summary>Its id.</summary>
    public string Id => Module.Id;

    /// <summary>Core module or extension.</summary>
    public ModuleTier Tier => Module.Tier;

    /// <summary>The modules it requires.</summary>
    public IReadOnlyList<string> Requires => Module.Requires;

    /// <summary>The modules it uses when they are on.</summary>
    public IReadOnlyList<string> Uses => Module.Uses;

    /// <summary>Everything it declared, in order.</summary>
    public IReadOnlyList<object> Contributions { get; }

    /// <summary>What it declared of one kind (<c>Of&lt;RightDefinition&gt;()</c>).</summary>
    public IEnumerable<T> Of<T>() => Contributions.OfType<T>();

    /// <summary>Asks <paramref name="module"/> to describe itself.</summary>
    public static ModuleManifest Describe(IBizModule module) => Describe(module, []);

    /// <summary>Asks <paramref name="module"/> to describe itself and adds <paramref name="more"/> (the kernel's parts from other packages).</summary>
    internal static ModuleManifest Describe(IBizModule module, IEnumerable<Action<ModuleBuilder>> more)
    {
        ArgumentNullException.ThrowIfNull(module);
        var builder = new ModuleBuilder(module.Id);
        module.Describe(builder);
        foreach (var part in more)
        {
            part(builder);
        }

        return new ModuleManifest(module, [.. builder.Contributions]);
    }

    public override string ToString() => Id;
}
