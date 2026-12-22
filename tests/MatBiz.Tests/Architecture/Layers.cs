using System.Reflection;
using MatBiz.Contracts.Records;
using MatBiz.Domain;
using MatBiz.Kernel.Hosting;
using MatBiz.Web.Hosting;

namespace MatBiz.Tests.Architecture;

/// <summary>
/// The assemblies of the layers (ARCHITECTURE section 3), loaded: the five fixed ones and every module, that is every <c>MatBiz.*.dll</c>
/// in the tests' output folder that is none of the five and no test assembly (the tests reference <c>src/Modules/**/*.csproj</c>).
/// </summary>
public static class Layers
{
    /// <summary><c>MatBiz.Domain</c>: pure rules.</summary>
    public static Assembly Domain { get; } = typeof(Rounding).Assembly;

    /// <summary><c>MatBiz.Contracts</c>: DTOs, names, events, read contracts.</summary>
    public static Assembly Contracts { get; } = typeof(RecordRef).Assembly;

    /// <summary><c>MatBiz.Kernel</c>: the module SDK and the core services.</summary>
    public static Assembly Kernel { get; } = typeof(IBizHost).Assembly;

    /// <summary><c>MatBiz.Web</c>: pages and API of the modules.</summary>
    public static Assembly Web { get; } = typeof(MatBizWeb).Assembly;

    /// <summary><c>MatBiz</c>: the standalone host.</summary>
    public static Assembly Host { get; } = typeof(Program).Assembly;

    /// <summary><c>MatBiz.Rendering</c> (V-07): the paper of documents, a layer of its own below the kernel, not a module and none of the five.</summary>
    public static Assembly Rendering { get; } = typeof(MatBiz.Rendering.DocumentPdf).Assembly;

    /// <summary>The five fixed layers.</summary>
    public static IReadOnlyList<Assembly> Fixed { get; } = [Domain, Contracts, Kernel, Web, Host];

    /// <summary>Every module (<c>MatBiz.Sample</c> …), by name.</summary>
    public static IReadOnlyList<Assembly> Modules { get; } = LoadModules();

    /// <summary>The kernel and every module: the code below the pages.</summary>
    public static IReadOnlyList<Assembly> KernelAndModules { get; } = [Kernel, .. Modules];

    /// <summary>Every MatBiz assembly: the five layers and the modules.</summary>
    public static IReadOnlyList<Assembly> All { get; } = [.. Fixed, .. Modules];

    /// <summary>The name of an assembly (<c>MatBiz.Sample</c>).</summary>
    public static string Name(Assembly assembly) => assembly.GetName().Name!;

    // A module that was removed from src/Modules can leave its dll behind in the output folder; only modules with a project count.
    private static List<Assembly> LoadModules()
    {
        var fixedNames = Fixed.Select(Name).Append(Name(Rendering)).ToHashSet(StringComparer.Ordinal);
        var projects = Repo.ModuleProjects().Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal);
        return [.. Directory.EnumerateFiles(AppContext.BaseDirectory, "MatBiz.*.dll")
            .Select(f => AssemblyName.GetAssemblyName(f))
            .Where(n => !fixedNames.Contains(n.Name!) && !n.Name!.EndsWith(".Tests", StringComparison.Ordinal) && projects.Contains(n.Name!))
            .OrderBy(n => n.Name, StringComparer.Ordinal)
            .Select(Assembly.Load)];
    }
}
