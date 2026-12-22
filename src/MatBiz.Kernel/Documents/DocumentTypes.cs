using System.Collections.Frozen;
using MatBiz.Contracts;
using MatBiz.Kernel.Modules;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// The register of the document types: every type of every installed module (from their manifests), checked once; per company only those of
/// the modules that are on.
/// </summary>
public interface IDocumentTypes
{
    /// <summary>Every type of every installed module, on or off.</summary>
    IReadOnlyList<DocumentTypeContribution> All { get; }

    /// <summary>The type <paramref name="typeId"/>, on or off; null when no installed module declares it.</summary>
    DocumentTypeContribution? Find(string? typeId);

    /// <summary>The types of the modules that are on in <paramref name="companyId"/>.</summary>
    IReadOnlyList<DocumentTypeContribution> On(long? companyId);

    /// <summary>
    /// The type <paramref name="typeId"/> when its module is on in <paramref name="companyId"/>.
    /// </summary>
    /// <exception cref="BizException"><c>not_found</c> (no such type), <c>module_off</c> (its module is off).</exception>
    DocumentTypeContribution Require(string? typeId, long? companyId);
}

/// <summary><see cref="IDocumentTypes"/> over <see cref="IModules"/>; refuses at its start what cannot be right (a programming error of a module).</summary>
internal sealed class DocumentTypes : IDocumentTypes
{
    private readonly IModules _modules;
    private readonly FrozenDictionary<string, DocumentTypeContribution> _byId;

    public DocumentTypes(IModules modules)
    {
        _modules = modules;
        All = modules.AllContributions<DocumentTypeContribution>();
        var problems = Problems(All).ToList();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException("The document types cannot start:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }

        _byId = All.ToFrozenDictionary(t => t.Definition.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<DocumentTypeContribution> All { get; }

    public DocumentTypeContribution? Find(string? typeId) => typeId is not null && _byId.TryGetValue(typeId, out var type) ? type : null;

    public IReadOnlyList<DocumentTypeContribution> On(long? companyId) => [.. All.Where(t => _modules.IsOn(t.Definition.ModuleId, companyId))];

    public DocumentTypeContribution Require(string? typeId, long? companyId)
    {
        var type = Find(typeId) ?? throw new BizException("not_found", "doc.Error.TypeUnknown", typeId ?? string.Empty);
        if (!_modules.IsOn(type.Definition.ModuleId, companyId))
        {
            throw new BizException("module_off", "modules.Error.Off");
        }

        return type;
    }

    /// <summary>What is wrong with the types: each one's own problems, a type or an API segment twice, a predecessor or counter type nobody declares.</summary>
    internal static IEnumerable<string> Problems(IReadOnlyList<DocumentTypeContribution> types)
    {
        var ids = types.Select(t => t.Definition.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var type in types)
        {
            var d = type.Definition;
            foreach (var problem in d.Problems())
            {
                yield return problem;
            }

            foreach (var missing in d.Predecessors.Append(d.CounterTypeId).OfType<string>().Where(p => !ids.Contains(p)))
            {
                yield return $"The document type '{d.Id}' names the type '{missing}', which no module declares.";
            }

            if (type.Handler is { } handler && !typeof(IDocumentTypeHandler).IsAssignableFrom(handler))
            {
                yield return $"The handler of the document type '{d.Id}' is no {nameof(IDocumentTypeHandler)}.";
            }
        }

        foreach (var twice in types.GroupBy(t => t.Definition.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            yield return $"The document type '{twice.Key}' is declared twice.";
        }

        foreach (var twice in types.GroupBy(t => (t.Definition.ModuleId, t.Definition.ApiSegment)).Where(g => g.Count() > 1))
        {
            yield return $"The module '{twice.Key.ModuleId}' has the API segment '{twice.Key.ApiSegment}' twice.";
        }
    }
}
