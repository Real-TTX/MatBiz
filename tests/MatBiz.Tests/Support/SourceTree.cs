namespace MatBiz.Tests.Support;

/// <summary>The folders of the repository, for tests that read the source (found by <c>MatBiz.slnx</c> above the test's output folder).</summary>
public static class SourceTree
{
    /// <summary>The folder with <c>MatBiz.slnx</c>.</summary>
    public static string Root { get; } = FindRoot();

    /// <summary><c>src</c>.</summary>
    public static string Src => Path.Combine(Root, "src");

    /// <summary>Every file under <paramref name="folder"/>, without <c>bin</c> and <c>obj</c>.</summary>
    public static IEnumerable<string> Files(string folder, string pattern = "*") =>
        Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj" or "node_modules"));

    /// <summary>A path relative to the repository with forward slashes (<c>src/MatBiz/wwwroot/css/app.css</c>).</summary>
    public static string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MatBiz.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("MatBiz.slnx was not found above " + AppContext.BaseDirectory);
    }
}
