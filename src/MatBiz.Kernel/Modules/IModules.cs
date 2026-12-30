using System.Collections.Concurrent;
using System.Collections.Frozen;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// The register of the modules (one object for the application): every installed module with its manifest, in the order of their
/// requirements, and which module is on in which company. A module that is off is gone everywhere that reads here: its rights, menu entries,
/// features, tiles, search and handlers; its data stay.
/// </summary>
public interface IModules
{
    /// <summary>Every installed module, those required by others first.</summary>
    IReadOnlyList<ModuleManifest> All { get; }

    /// <summary>The manifest of the kernel (id <c>kernel</c>): always on, never switchable, not in <see cref="All"/>.</summary>
    ModuleManifest Kernel { get; }

    /// <summary>The installed module <paramref name="id"/>; null when there is none.</summary>
    ModuleManifest? Find(string? id);

    /// <summary>
    /// Whether <paramref name="id"/> is on in <paramref name="companyId"/>: the stored state decides; without one a core module is on and an
    /// extension off; and only while everything it requires is on. The kernel is always on; without a company no module is.
    /// </summary>
    bool IsOn(string id, long? companyId);

    /// <summary>The modules that are on in <paramref name="companyId"/>, in the order of <see cref="All"/>.</summary>
    IReadOnlyList<ModuleManifest> On(long? companyId);

    /// <summary>What the kernel and the modules that are on in <paramref name="companyId"/> declared of one kind.</summary>
    IReadOnlyList<T> Contributions<T>(long? companyId);

    /// <summary>What the kernel and every installed module declared of one kind (catalogues, migrations).</summary>
    IReadOnlyList<T> AllContributions<T>();

    /// <summary>The rights of the modules that are on in <paramref name="companyId"/> (K-04 adds the kernel's), without those whose <see cref="RightDefinition.WithModule"/> is off.</summary>
    IReadOnlyList<RightDefinition> RightsOf(long? companyId);

    /// <summary>The features of the modules that are on in <paramref name="companyId"/>, those with a condition only when it says yes.</summary>
    Task<IReadOnlyList<string>> FeaturesAsync(long? companyId, CancellationToken ct = default);
}

/// <summary>The empty implementation of a read contract for while its module is off (<c>AddContractFallback</c>).</summary>
internal sealed record ContractFallback(Type Contract, Type Fallback);

/// <summary>A part of the kernel's manifest from another package of the kernel (<c>DescribeKernel</c>).</summary>
internal sealed record KernelPart(Action<ModuleBuilder> Describe);

/// <summary>
/// <see cref="IModules"/>: built once from the manifests registered by <c>AddBizModule</c>; the constructor refuses manifests with problems
/// (<see cref="ModuleRules.Problems"/>) and read contracts without an empty implementation. The state per company is kept in memory and
/// replaced after every switch (<see cref="Replace"/>); one process (one container) is the only writer.
/// </summary>
internal sealed class ModuleRegistry : IModules, Hosting.IDatabaseCache
{
    private static readonly IReadOnlyDictionary<string, bool> NoRows = FrozenDictionary<string, bool>.Empty;

    private readonly FrozenDictionary<string, ModuleManifest> _byId;
    private readonly FrozenDictionary<Type, Type> _fallbacks;
    private readonly IServiceScopeFactory? _scopes;
    private readonly ConcurrentDictionary<long, IReadOnlyDictionary<string, bool>> _states = new();
    private long _version;

    public ModuleRegistry(
        IEnumerable<ModuleManifest> modules,
        IEnumerable<KernelPart> kernelParts,
        IEnumerable<ContractFallback> fallbacks,
        IServiceScopeFactory? scopes)
    {
        var list = modules.ToList();
        var fallbackList = fallbacks.ToList();
        var problems = ModuleRules.Problems(list).ToList();
        var contracts = fallbackList.GroupBy(f => f.Contract).ToDictionary(g => g.Key, g => g.Last().Fallback);
        foreach (var provided in list.SelectMany(m => m.Of<ProvidedContract>()))
        {
            if (!contracts.ContainsKey(provided.Contract))
            {
                problems.Add($"Module '{provided.ModuleId}': the read contract {provided.Contract.Name} has no empty implementation (services.AddContractFallback<{provided.Contract.Name}, …>()).");
            }
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException("The modules cannot start:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }

        All = ModuleRules.Order(list);
        _byId = All.ToFrozenDictionary(m => m.Id, StringComparer.Ordinal);
        _fallbacks = contracts.ToFrozenDictionary();
        Kernel = ModuleManifest.Describe(new KernelManifest(), kernelParts.Select(p => p.Describe));
        _scopes = scopes;
    }

    public IReadOnlyList<ModuleManifest> All { get; }

    public ModuleManifest Kernel { get; }

    public ModuleManifest? Find(string? id) => id is not null && _byId.TryGetValue(id, out var module) ? module : null;

    public bool IsOn(string id, long? companyId)
    {
        if (id == KernelManifest.ModuleId)
        {
            return true;
        }

        return companyId is { } company && Find(id) is { } module && IsOn(module, StateOf(company), 0);
    }

    public IReadOnlyList<ModuleManifest> On(long? companyId)
    {
        if (companyId is not { } company)
        {
            return [];
        }

        var state = StateOf(company);
        return [.. All.Where(m => IsOn(m, state, 0))];
    }

    public IReadOnlyList<T> Contributions<T>(long? companyId) => [.. Kernel.Of<T>(), .. On(companyId).SelectMany(m => m.Of<T>())];

    public IReadOnlyList<T> AllContributions<T>() => [.. Kernel.Of<T>(), .. All.SelectMany(m => m.Of<T>())];

    public IReadOnlyList<RightDefinition> RightsOf(long? companyId) =>
        [.. Contributions<RightDefinition>(companyId).Where(r => r.WithModule is not { } other || IsOn(other, companyId))];

    public async Task<IReadOnlyList<string>> FeaturesAsync(long? companyId, CancellationToken ct = default)
    {
        var features = Contributions<FeatureDefinition>(companyId);
        if (features.Count == 0 || companyId is not { } company)
        {
            return [];
        }

        var names = new List<string>();
        AsyncServiceScope? scope = null;
        try
        {
            foreach (var feature in features)
            {
                if (feature.Condition is null)
                {
                    names.Add(feature.Name);
                    continue;
                }

                if (_scopes is null)
                {
                    continue;
                }

                // a condition is asked as the system of the company, in a scope of its own (it may read settings, connections …)
                scope ??= _scopes.CreateAsyncScope();
                var services = scope.Value.ServiceProvider;
                using (services.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
                {
                    // made inside too: what it takes may be the contract of a module, and which one answers is decided by the company when it is made
                    var condition = (IFeatureCondition)services.GetRequiredService(feature.Condition);
                    if (await condition.IsAvailableAsync(company, ct))
                    {
                        names.Add(feature.Name);
                    }
                }
            }
        }
        finally
        {
            if (scope is { } open)
            {
                await open.DisposeAsync();
            }
        }

        return names;
    }

    // ------------------------------------------------------------------------------------------------------------- the kernel's side

    /// <summary>The empty implementation of <paramref name="contract"/>; null when none is registered.</summary>
    internal Type? FallbackOf(Type contract) => _fallbacks.GetValueOrDefault(contract);

    /// <summary>The stored state of <paramref name="companyId"/> (module → on); empty until it was loaded or written.</summary>
    internal IReadOnlyDictionary<string, bool> StateOf(long companyId) => _states.GetValueOrDefault(companyId) ?? NoRows;

    /// <summary>Replaces the state of <paramref name="companyId"/> after it was loaded or switched.</summary>
    internal void Replace(long companyId, IReadOnlyDictionary<string, bool> state)
    {
        _states[companyId] = state.ToFrozenDictionary(StringComparer.Ordinal);
        Interlocked.Increment(ref _version);
    }

    /// <summary>Forgets the state of every company (a restore replaced the database, K-19); <c>ModuleStartup.PrepareAsync</c> loads it again.</summary>
    public void Clear()
    {
        _states.Clear();
        Interlocked.Increment(ref _version);
    }

    /// <summary>Goes up with every change of the state of a company (a switch, a new company, a restore): the platform's catalogue reads anew (C-01).</summary>
    internal long Version => Interlocked.Read(ref _version);

    private bool IsOn(ModuleManifest module, IReadOnlyDictionary<string, bool> state, int depth)
    {
        var on = state.TryGetValue(module.Id, out var stored) ? stored : module.Tier == ModuleTier.Core;

        // the requirements have no circle (checked at the start); the depth only guards against a mistake
        return on && depth < 64 && module.Requires.All(r => Find(r) is { } required && IsOn(required, state, depth + 1));
    }
}
