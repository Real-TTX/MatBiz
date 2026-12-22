using System.Reflection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Editions;

/// <summary>A file of an industry from somewhere other than the kernel's own folder (the tests).</summary>
/// <param name="Name">The name of the file (<c>probe.json</c>).</param>
/// <param name="Json">Its content.</param>
internal sealed record EditionSource(string Name, string Json);

/// <summary>
/// The industries of the installation (K-06): every file <c>src/MatBiz.Kernel/Editions/*.json</c> embedded in the kernel (those under
/// <c>Editions/Development/</c> only with <c>Modules:Sample</c>, like the sample module), read and checked once at the start
/// (<see cref="EditionRules.Problems"/>). A file with a problem is not offered; the log says why.
/// </summary>
public sealed class EditionCatalog
{
    private const string Prefix = "MatBiz.Kernel.Editions.";
    private const string DevelopmentPrefix = Prefix + "Development.";

    private readonly IReadOnlyDictionary<string, EditionFile> _byId;

    internal EditionCatalog(IEnumerable<EditionSource> sources, bool development, EditionKnown known, ILogger<EditionCatalog>? logger)
    {
        var files = Embedded(development).Concat(sources).Select(s => EditionFile.Read(s.Name, s.Json)).ToList();
        var problems = new List<string>();
        var good = new List<EditionFile>();
        foreach (var file in files)
        {
            var own = EditionRules.Problems(file, known).ToList();
            if (good.Any(g => g.Id == file.Id))
            {
                own.Add($"Edition '{file.Id}' ({file.Source}): the id is used by another file.");
            }

            if (own.Count == 0)
            {
                good.Add(file);
            }
            else
            {
                problems.AddRange(own);
            }
        }

        foreach (var problem in problems)
        {
            logger?.LogError("An industry is not offered: {Problem}", problem);
        }

        Problems = problems;
        All = [.. good.OrderBy(f => f.Order).ThenBy(f => f.Id, StringComparer.Ordinal)];
        _byId = All.ToDictionary(f => f.Id, StringComparer.Ordinal);
    }

    /// <summary>Every industry that is offered, by order.</summary>
    public IReadOnlyList<EditionFile> All { get; }

    /// <summary>What is wrong with the files that are not offered.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>The industry <paramref name="id"/>; null when there is none (or its file has a problem).</summary>
    public EditionFile? Find(string? id) => id is not null && _byId.TryGetValue(id, out var file) ? file : null;

    /// <summary>The files embedded in the kernel: <c>Editions/*.json</c>, and <c>Editions/Development/*.json</c> with <paramref name="development"/>.</summary>
    internal static IEnumerable<EditionSource> Embedded(bool development)
    {
        var assembly = typeof(EditionCatalog).Assembly;
        foreach (var resource in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            if (!resource.StartsWith(Prefix, StringComparison.Ordinal) || !resource.EndsWith(".json", StringComparison.Ordinal))
            {
                continue;
            }

            var isDevelopment = resource.StartsWith(DevelopmentPrefix, StringComparison.Ordinal);
            var name = resource[(isDevelopment ? DevelopmentPrefix : Prefix).Length..];
            if (name.Count(c => c == '.') != 1 || (isDevelopment && !development))
            {
                continue;
            }

            yield return new EditionSource(name, Read(assembly, resource));
        }
    }

    private static string Read(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The file {resource} cannot be read.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
