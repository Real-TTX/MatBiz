using System.Reflection;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// Finds the modules next to the application: every <c>MatBiz.*.dll</c> except the fixed layers (Domain, Contracts, Kernel, Web, the host)
/// and test assemblies, and in it every public, non-abstract <see cref="IBizModule"/> with a constructor without parameters. A module marked
/// <see cref="DevelopmentModuleAttribute"/> (the sample module) counts only with <see cref="DevelopmentSwitch"/>.
/// </summary>
public static class ModuleDiscovery
{
    /// <summary>The configuration key that takes the development modules in (development and tests only).</summary>
    public const string DevelopmentSwitch = "Modules:Sample";

    private static readonly HashSet<string> Layers = new(StringComparer.OrdinalIgnoreCase)
    {
        "MatBiz", "MatBiz.Domain", "MatBiz.Contracts", "MatBiz.Kernel", "MatBiz.Web", "MatBiz.Host",
    };

    /// <summary>The modules of the assemblies in <paramref name="directory"/>, by assembly and type name.</summary>
    /// <param name="directory">The folder of the application.</param>
    /// <param name="development">Whether the development modules count.</param>
    public static IReadOnlyList<IBizModule> Find(string directory, bool development)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return [.. Directory.EnumerateFiles(directory, "MatBiz.*.dll")
            .Select(AssemblyName.GetAssemblyName)
            .Where(n => n.Name is { } name && !Layers.Contains(name) && !name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Name, StringComparer.Ordinal)
            .SelectMany(n => Instantiate(Assembly.Load(n), development))];
    }

    /// <summary>The modules of <paramref name="assembly"/>: its public, non-abstract <see cref="IBizModule"/> types with a constructor without parameters.</summary>
    public static IEnumerable<IBizModule> Instantiate(Assembly assembly, bool development)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetExportedTypes()
            .Where(t => typeof(IBizModule).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false } && t.GetConstructor(Type.EmptyTypes) is not null)
            .Where(t => development || !t.IsDefined(typeof(DevelopmentModuleAttribute), inherit: false))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (IBizModule)Activator.CreateInstance(t)!);
    }
}
