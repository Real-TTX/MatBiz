using System.Collections.Concurrent;

namespace MatBiz.Tests.Architecture;

/// <summary>The repository the tests run in: its root and its source files.</summary>
public static class Repo
{
    private static readonly Lazy<string> RootPath = new(FindRoot);

    /// <summary>The folders found once: the rules of the texts ask for every key, and a walk through src for each took minutes.</summary>
    private static readonly ConcurrentDictionary<string, string?> ProjectFolders = new(StringComparer.Ordinal);

    /// <summary>The folder with <c>MatBiz.slnx</c>, found upwards from the tests' output folder.</summary>
    public static string Root => RootPath.Value;

    /// <summary>The folder <c>src</c>.</summary>
    public static string Src => Path.Combine(Root, "src");

    /// <summary>The folder of the modules, <c>src/Modules</c>.</summary>
    public static string Modules => Path.Combine(Src, "Modules");

    /// <summary>The folder of MatBiz.Web, <c>src/MatBiz.Web</c>.</summary>
    public static string Web => Path.Combine(Src, "MatBiz.Web");

    /// <summary>The folder of the host, <c>src/MatBiz</c>.</summary>
    public static string Host => Path.Combine(Src, "MatBiz");

    /// <summary>The folder of the kernel, <c>src/MatBiz.Kernel</c>.</summary>
    public static string Kernel => Path.Combine(Src, "MatBiz.Kernel");

    /// <summary>
    /// Every file below <paramref name="folder"/> with one of <paramref name="extensions"/> (<c>.cs</c>, <c>.cshtml</c> …), without the build
    /// output (<c>bin</c>, <c>obj</c>) and without <c>node_modules</c>; empty when the folder does not exist.
    /// </summary>
    public static IEnumerable<string> SourceFiles(string folder, params string[] extensions)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) && !IsBuildOutput(f))
            .Order(StringComparer.Ordinal);
    }

    /// <summary>The path of <paramref name="file"/> relative to the root, with forward slashes (<c>src/MatBiz.Web/…</c>).</summary>
    public static string Relative(string file) => Path.GetRelativePath(Root, file).Replace('\\', '/');

    /// <summary>The folder of the project that builds <paramref name="assemblyName"/> (<c>src/**/&lt;name&gt;.csproj</c>); null when there is none.</summary>
    public static string? ProjectFolder(string assemblyName) => ProjectFolders.GetOrAdd(assemblyName, static name =>
        SourceFiles(Src, ".csproj").FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.Ordinal)) is { } project
            ? Path.GetDirectoryName(project)
            : null);

    /// <summary>The project file of every module (<c>src/Modules/*/*.csproj</c>).</summary>
    public static IEnumerable<string> ModuleProjects() =>
        Directory.Exists(Modules)
            ? Directory.EnumerateDirectories(Modules).SelectMany(d => Directory.EnumerateFiles(d, "*.csproj")).Order(StringComparer.Ordinal)
            : [];

    private static bool IsBuildOutput(string file)
    {
        var parts = file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Any(p => p is "bin" or "obj" or "node_modules");
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MatBiz.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("MatBiz.slnx not found above " + AppContext.BaseDirectory);
    }
}
