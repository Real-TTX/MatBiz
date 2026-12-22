using System.Collections.Concurrent;
using System.Collections.Frozen;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace MatBiz.Kernel.Settings;

/// <summary>A stored value of a level as the cache keeps it: the stored text (a secret still encrypted) and the revision of its row.</summary>
internal sealed record StoredSetting(string? Value, bool IsSecret, long Revision);

/// <summary>The stored values of one level (a company or the installation) and one module, by key.</summary>
internal sealed record StoredLevel(IReadOnlyDictionary<string, StoredSetting> Values)
{
    public static StoredLevel Of(IEnumerable<Setting> rows) =>
        new(rows.ToFrozenDictionary(r => r.Key, r => new StoredSetting(r.Value, r.IsSecret, r.Revision), StringComparer.Ordinal));
}

/// <summary>
/// A variable of the environment that wins over a setting when it is set (<c>MAT_PUBLIC_URL</c> over <c>publicUrl</c> of the kernel).
/// </summary>
/// <param name="ModuleId">The module of the setting.</param>
/// <param name="Key">The key of the setting.</param>
/// <param name="Variable">The name of the variable (read from the configuration of the host).</param>
internal sealed record SettingOverride(string ModuleId, string Key, string Variable);

/// <summary>
/// The values read per level and module, for the process (one container is the only writer): filled on first read, emptied for a level and a
/// module when <see cref="SettingsService"/> saves there.
/// </summary>
internal sealed class SettingsCache : Hosting.IDatabaseCache
{
    private readonly ConcurrentDictionary<(long? CompanyId, string ModuleId), StoredLevel> _levels = new();

    public bool TryGet(long? companyId, string moduleId, out StoredLevel level) =>
        _levels.TryGetValue((companyId, moduleId), out level!);

    public void Set(long? companyId, string moduleId, StoredLevel level) => _levels[(companyId, moduleId)] = level;

    public void Forget(long? companyId, string moduleId) => _levels.TryRemove((companyId, moduleId), out _);

    /// <summary>Forgets every level (a restore replaced the database, K-19).</summary>
    public void Clear() => _levels.Clear();
}

/// <summary>
/// Reading settings for <see cref="SettingsService"/>, <see cref="IModuleSettings{TModule}"/> and <see cref="IKernelSettings"/>: the definitions
/// of a module, the stored values of a level (through <see cref="SettingsCache"/>) and the value that holds: the variable that wins, the value
/// of the company, the value of the installation, the default. Rows are filtered by company by hand (the query filter of the companies does
/// not apply to <see cref="Setting"/>).
/// </summary>
internal sealed class SettingsStore(KernelDbContext db, IModules modules, SettingsCache cache, ISecretProtector secrets, IEnumerable<SettingOverride> overrides, IConfiguration? configuration)
{
    /// <summary>Whether <paramref name="moduleId"/> is the kernel or an installed module.</summary>
    public bool Exists(string? moduleId) => moduleId == KernelManifest.ModuleId || modules.Find(moduleId) is not null;

    /// <summary>The manifest of <paramref name="moduleId"/>: the kernel's or an installed module's; null for none.</summary>
    public ModuleManifest? Manifest(string? moduleId) => moduleId == KernelManifest.ModuleId ? modules.Kernel : modules.Find(moduleId);

    /// <summary>The settings <paramref name="moduleId"/> declared, in order (with what MatBiz remembers by itself); none for an unknown module.</summary>
    public IReadOnlyList<SettingDefinition> Definitions(string? moduleId) => Manifest(moduleId)?.Of<SettingDefinition>().ToList() ?? [];

    /// <summary>The settings of <paramref name="moduleId"/> a person chooses: without what MatBiz remembers by itself (<see cref="SettingDefinition.IsState"/>).</summary>
    public IReadOnlyList<SettingDefinition> Choices(string? moduleId) => [.. Definitions(moduleId).Where(d => !d.IsState)];

    /// <summary>The keys of <paramref name="moduleId"/> MatBiz remembers by itself: they do not count for the revision of a level.</summary>
    public IReadOnlySet<string> StateKeys(string moduleId) => Definitions(moduleId).Where(d => d.IsState).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>The stored values of a level (<paramref name="companyId"/> null: the installation).</summary>
    public StoredLevel Level(long? companyId, string moduleId)
    {
        if (cache.TryGet(companyId, moduleId, out var level))
        {
            return level;
        }

        level = StoredLevel.Of(Rows(companyId, moduleId).AsNoTracking().ToList());
        cache.Set(companyId, moduleId, level);
        return level;
    }

    /// <summary>The stored values of a level (<paramref name="companyId"/> null: the installation).</summary>
    public async Task<StoredLevel> LevelAsync(long? companyId, string moduleId, CancellationToken ct)
    {
        if (cache.TryGet(companyId, moduleId, out var level))
        {
            return level;
        }

        level = StoredLevel.Of(await Rows(companyId, moduleId).AsNoTracking().ToListAsync(ct));
        cache.Set(companyId, moduleId, level);
        return level;
    }

    /// <summary>The rows of a level, to be changed (tracked, not from the cache).</summary>
    public Task<List<Setting>> RowsForChangeAsync(long? companyId, string moduleId, CancellationToken ct) =>
        Rows(companyId, moduleId).ToListAsync(ct);

    /// <summary>Forgets what the cache holds of a level.</summary>
    public void Forget(long? companyId, string moduleId) => cache.Forget(companyId, moduleId);

    /// <summary>
    /// The value that holds in <paramref name="companyId"/>: the variable that wins, else the company's own (a setting of
    /// <see cref="SettingScope.Company"/>), else the installation's, else the default. A secret comes back decrypted; one that cannot be read is
    /// no value.
    /// </summary>
    public string? Resolve(string moduleId, SettingDefinition definition, long? companyId) =>
        Resolve(definition, Overridden(moduleId, definition.Key), Own(definition, companyId, c => Level(c, moduleId)), Level(null, moduleId));

    /// <inheritdoc cref="Resolve(string, SettingDefinition, long?)"/>
    public async Task<string?> ResolveAsync(string moduleId, SettingDefinition definition, long? companyId, CancellationToken ct)
    {
        var own = definition.Scope == SettingScope.Company && companyId is { } company ? await LevelAsync(company, moduleId, ct) : null;
        return Resolve(definition, Overridden(moduleId, definition.Key), own, await LevelAsync(null, moduleId, ct));
    }

    /// <summary>The plain value of a stored one: a secret decrypted (null when it cannot be read), else as stored.</summary>
    public string? Plain(StoredSetting? stored) =>
        stored?.Value is not { } value ? null : stored.IsSecret ? secrets.Unprotect(value) : value;

    /// <summary>The value of the variable that wins over the setting; null when there is none or it is not set.</summary>
    public string? Overridden(string moduleId, string key)
    {
        var variable = overrides.FirstOrDefault(o => o.ModuleId == moduleId && o.Key == key)?.Variable;
        return variable is null || configuration?[variable] is not { Length: > 0 } value ? null : value;
    }

    private static StoredLevel? Own(SettingDefinition definition, long? companyId, Func<long, StoredLevel> level) =>
        definition.Scope == SettingScope.Company && companyId is { } company ? level(company) : null;

    private string? Resolve(SettingDefinition definition, string? overridden, StoredLevel? own, StoredLevel installation)
    {
        if (overridden is not null)
        {
            return overridden;
        }

        if (own is not null && Plain(own.Values.GetValueOrDefault(definition.Key)) is { Length: > 0 } companyValue)
        {
            return companyValue;
        }

        return Plain(installation.Values.GetValueOrDefault(definition.Key)) is { Length: > 0 } installationValue ? installationValue : definition.Default;
    }

    private IQueryable<Setting> Rows(long? companyId, string moduleId) =>
        companyId is { } company
            ? db.Set<Setting>().Where(s => s.CompanyId == company && s.ModuleId == moduleId)
            : db.Set<Setting>().Where(s => s.CompanyId == null && s.ModuleId == moduleId);
}
