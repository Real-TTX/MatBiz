using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Lists;

/// <summary>
/// A list a module offers to the pages of the saved views (<c>/Views</c>): its id, the address of its page and how to describe it (the
/// module's <c>ListDefinitionAsync</c>). Registered by the module with <see cref="ListSources.AddList"/>.
/// </summary>
/// <param name="ListId">The id of the list, <c>&lt;module&gt;.&lt;things&gt;</c>; the part before the dot names the module.</param>
/// <param name="Href">The address of the list's page (<c>/sample</c>).</param>
/// <param name="Describe">Describes the list for the one who acts; null when they may not read it (the catalogue leaves it out).</param>
public sealed record ListSource(string ListId, string Href, Func<IServiceProvider, CancellationToken, Task<ListDefinitionDto?>> Describe)
{
    /// <summary>The module of the list: the part of <see cref="ListId"/> before the first dot.</summary>
    public string ModuleId => ListId.Split('.')[0];
}

/// <summary>A list with the address of its page.</summary>
/// <param name="Definition">What the list offers.</param>
/// <param name="Href">The address of its page.</param>
public sealed record ListLink(ListDefinitionDto Definition, string Href);

/// <summary>Registering the lists of a module.</summary>
public static class ListSources
{
    /// <summary>
    /// Makes the list <paramref name="listId"/> known to the pages of the saved views: <paramref name="href"/> is its page,
    /// <paramref name="describe"/> its definition (<c>(sp, ct) =&gt; sp.GetRequiredService&lt;NoteService&gt;().ListDefinitionAsync(ct)</c>).
    /// </summary>
    public static IServiceCollection AddList(
        this IServiceCollection services,
        string listId,
        string href,
        Func<IServiceProvider, CancellationToken, Task<ListDefinitionDto>> describe)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(listId);
        ArgumentException.ThrowIfNullOrEmpty(href);
        ArgumentNullException.ThrowIfNull(describe);
        services.AddSingleton(new ListSource(listId, href, async (sp, ct) => await describe(sp, ct)));
        return services;
    }
}

/// <summary>The lists of the modules that are on in the actor's company and that the actor may read, each with its definition and its page.</summary>
public sealed class ListCatalog
{
    private readonly IBizHost _host;
    private readonly IModules _modules;
    private readonly IServiceProvider _services;
    private readonly IReadOnlyList<ListSource> _sources;

    internal ListCatalog(IBizHost host, IModules modules, IServiceProvider services, IEnumerable<ListSource> sources)
    {
        _host = host;
        _modules = modules;
        _services = services;
        _sources = [.. sources];
    }

    /// <summary>The list <paramref name="listId"/>; null when no module that is on offers it to the one who acts.</summary>
    public async Task<ListLink?> FindAsync(string? listId, CancellationToken ct = default)
    {
        var source = _sources.FirstOrDefault(s => s.ListId == listId);
        return source is not null && IsOn(source) && await source.Describe(_services, ct) is { } definition ? new ListLink(definition, source.Href) : null;
    }

    /// <summary>Every list of the modules that are on that the one who acts may read, by the id of the list.</summary>
    public async Task<IReadOnlyList<ListLink>> AllAsync(CancellationToken ct = default)
    {
        var lists = new List<ListLink>();
        foreach (var source in _sources.Where(IsOn).OrderBy(s => s.ListId, StringComparer.Ordinal))
        {
            if (await source.Describe(_services, ct) is { } definition)
            {
                lists.Add(new ListLink(definition, source.Href));
            }
        }

        return lists;
    }

    private bool IsOn(ListSource source) => source.ModuleId == KernelManifest.ModuleId || _modules.IsOn(source.ModuleId, _host.Actor.CompanyId);
}
