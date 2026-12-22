using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;

namespace MatBiz.Kernel.Settings;

/// <summary>
/// The values of the settings of one module in the company of the one who acts: the company's own value, else the installation's, else the
/// default. A key the module did not declare is a mistake of the code (<see cref="ArgumentException"/>): no module reads another one's settings.
/// </summary>
public interface ISettingValues
{
    /// <summary>The keys this reader knows: the settings of its module.</summary>
    IReadOnlyList<string> Keys { get; }

    /// <summary>The value of <paramref name="key"/> (a secret decrypted); null for none.</summary>
    /// <exception cref="ArgumentException">The module declared no setting <paramref name="key"/>.</exception>
    string? Get(string key);

    /// <summary>
    /// The value the company of the one who acts stored itself for <paramref name="key"/>: neither the installation's nor the default; null for
    /// none (X-04: a value the whole installation once kept by default must not stand for a company).
    /// </summary>
    /// <exception cref="ArgumentException">The module declared no setting <paramref name="key"/>.</exception>
    string? GetOwn(string key);

    /// <summary>Whether <paramref name="key"/> is <c>true</c>.</summary>
    /// <exception cref="ArgumentException">The module declared no setting <paramref name="key"/>.</exception>
    bool GetBool(string key);

    /// <summary>The whole number of <paramref name="key"/>; <paramref name="fallback"/> for none or one that is no whole number.</summary>
    /// <exception cref="ArgumentException">The module declared no setting <paramref name="key"/>.</exception>
    int GetInt(string key, int fallback);

    /// <summary>The number of <paramref name="key"/>; <paramref name="fallback"/> for none or one that is no number.</summary>
    /// <exception cref="ArgumentException">The module declared no setting <paramref name="key"/>.</exception>
    decimal GetDecimal(string key, decimal fallback);
}

/// <summary>
/// The settings of the module <typeparamref name="TModule"/> (scoped): a module takes <c>IModuleSettings&lt;ItsModule&gt;</c> and so only ever
/// sees its own settings; it cannot name another module's class (no module references another one, F-04).
/// </summary>
/// <typeparam name="TModule">The class of the module.</typeparam>
public interface IModuleSettings<TModule> : ISettingValues
    where TModule : IBizModule;

/// <summary>The kernel's own settings (id <c>kernel</c>, <see cref="KernelSettings"/>), scoped.</summary>
public interface IKernelSettings : ISettingValues;

/// <summary>The values of one module for the actor's company; <see cref="SettingsStore"/> reads them through its cache.</summary>
internal abstract class SettingValues : ISettingValues
{
    private readonly IBizHost _host;
    private readonly SettingsStore _store;
    private readonly string _moduleId;
    private readonly Dictionary<string, SettingDefinition> _definitions;

    protected SettingValues(IBizHost host, SettingsStore store, string moduleId)
    {
        _host = host;
        _store = store;
        _moduleId = moduleId;
        _definitions = store.Definitions(moduleId).ToDictionary(d => d.Key, StringComparer.Ordinal);
        Keys = [.. _definitions.Keys];
    }

    public IReadOnlyList<string> Keys { get; }

    public string? Get(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!_definitions.TryGetValue(key, out var definition))
        {
            throw new ArgumentException($"The module '{_moduleId}' declares no setting '{key}'.", nameof(key));
        }

        return _store.Resolve(_moduleId, definition, _host.Actor.CompanyId);
    }

    public string? GetOwn(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!_definitions.ContainsKey(key))
        {
            throw new ArgumentException($"The module '{_moduleId}' declares no setting '{key}'.", nameof(key));
        }

        return _host.Actor.CompanyId is { } company && _store.Plain(_store.Level(company, _moduleId).Values.GetValueOrDefault(key)) is { Length: > 0 } value
            ? value
            : null;
    }

    public bool GetBool(string key) => string.Equals(Get(key), "true", StringComparison.OrdinalIgnoreCase);

    public int GetInt(string key, int fallback) =>
        SettingRules.TryNumber(Get(key), out var number) && number == decimal.Truncate(number) && number is >= int.MinValue and <= int.MaxValue ? (int)number : fallback;

    public decimal GetDecimal(string key, decimal fallback) => SettingRules.TryNumber(Get(key), out var number) ? number : fallback;
}

/// <summary><see cref="IModuleSettings{TModule}"/>: the module is found in the register by its class.</summary>
internal sealed class ModuleSettings<TModule>(IBizHost host, SettingsStore store, IModules modules)
    : SettingValues(host, store, IdOf(modules)), IModuleSettings<TModule>
    where TModule : IBizModule
{
    private static string IdOf(IModules modules) =>
        modules.All.FirstOrDefault(m => m.Module is TModule)?.Id
        ?? throw new InvalidOperationException($"The module {typeof(TModule).Name} is not installed.");
}

/// <summary><see cref="IKernelSettings"/>.</summary>
internal sealed class KernelSettingValues(IBizHost host, SettingsStore store)
    : SettingValues(host, store, KernelManifest.ModuleId), IKernelSettings;
