namespace MatBiz.Tests.Architecture;

/// <summary>The rules of the client API (K-16): the request stays at the edge, and every endpoint of the API has its owner.</summary>
public static partial class ArchitectureRules
{
    /// <summary>
    /// No <c>HttpContext</c> below the API and the pages: in <paramref name="projectFolder"/> (MatBiz.Web, the host) only the files of
    /// <paramref name="edges"/> (folders with a slash at the end, or single files, relative to the project) name the request; services, models
    /// and helpers below them take <c>IBizHost</c>. Comment lines do not count.
    /// </summary>
    public static IReadOnlyList<string> RequestBelowTheEdge(string projectFolder, IReadOnlyCollection<string> edges) =>
        [.. Repo.SourceFiles(projectFolder, ".cs")
            .Where(f =>
            {
                var relative = Path.GetRelativePath(projectFolder, f).Replace('\\', '/');
                return !edges.Any(e => e.EndsWith('/') ? relative.StartsWith(e, StringComparison.Ordinal) : relative == e);
            })
            .SelectMany(Lines)
            .Where(l => !IsCommentLine(l.Text) && RequestRegex().IsMatch(l.Text))
            .Select(l => $"{l.Where}: {l.Text.Trim()}")];

    /// <summary>An endpoint of the client API as the routing knows it.</summary>
    /// <param name="Route">Its route (<c>/api/apps/v1/contacts/contacts</c>).</param>
    /// <param name="Module">The module of its <c>ModuleEndpointMetadata</c>; null for none.</param>
    /// <param name="Owner">The type its handler is declared in (the outermost one); null when unknown.</param>
    public sealed record ClientEndpoint(string Route, string? Module, Type? Owner);

    /// <summary>
    /// Every endpoint below <c>/api/apps/v1/&lt;id&gt;</c> of an installed module belongs to that module (and a module's endpoints live there);
    /// every other endpoint is the kernel's: its handler is declared in a namespace of <paramref name="kernelNamespaces"/> (<c>Api/Kernel</c>, the
    /// group itself, the host's sign-in of devices).
    /// </summary>
    public static IReadOnlyList<string> ForeignClientEndpoints(IEnumerable<ClientEndpoint> endpoints, IReadOnlySet<string> moduleIds, IReadOnlyCollection<string> kernelNamespaces)
    {
        var violations = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var segments = endpoint.Route.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var first = segments.Length > 3 ? segments[3] : string.Empty;
            if (endpoint.Module is { } module)
            {
                if (first != module)
                {
                    violations.Add($"{endpoint.Route} belongs to the module {module} but is not below /api/apps/v1/{module}");
                }
            }
            else if (moduleIds.Contains(first))
            {
                violations.Add($"{endpoint.Route} is below the module {first} but does not belong to it");
            }
            else if (endpoint.Owner?.Namespace is not { } space || !kernelNamespaces.Contains(space))
            {
                violations.Add($"{endpoint.Route} belongs to no module and is not in Api/Kernel ({endpoint.Owner?.FullName ?? "unknown"})");
            }
        }

        return violations;
    }
}
