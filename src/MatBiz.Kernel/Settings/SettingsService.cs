using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Settings;

/// <summary>
/// The settings of the kernel and the modules in the database (K-09, ARCHITECTURE 5.1): a value per company, a value for the installation and
/// the default of the definition, read in that order. A secret is stored encrypted (<see cref="ISecretProtector"/>) and never given back, only
/// whether it is set. Saving checks every value against its definition (<see cref="SettingRules"/>), writes one row per changed key, empties
/// the cache of the level and writes <c>settings.changed</c> to the audit log with the module, the level and the names of the keys, never values.
/// <para>
/// Rights: the level of a company needs a company, <see cref="KernelRights.SettingsManage"/> and the module on in it; the level of the
/// installation needs an administrator (<see cref="BizActor.IsAdmin"/>) and, when the administrator works in a company, the module on there.
/// </para>
/// </summary>
public sealed class SettingsService
{
    /// <summary>The action of the audit log for a change of settings.</summary>
    public const string ChangedAction = "settings.changed";

    /// <summary>The code of a module that is off in the actor's company.</summary>
    public const string ModuleOff = "module_off";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly SettingsStore _store;
    private readonly IModules _modules;
    private readonly ISecretProtector _secrets;
    private readonly IAuditLog _audit;

    // the context is internal, so the constructor is too: the kernel registers a factory
    internal SettingsService(IBizHost host, KernelDbContext db, SettingsStore store, IModules modules, ISecretProtector secrets, IAuditLog audit)
    {
        _host = host;
        _db = db;
        _store = store;
        _modules = modules;
        _secrets = secrets;
        _audit = audit;
    }

    /// <summary>The name of a level in the API and the audit log: <c>company</c> or <c>global</c>.</summary>
    public static string LevelName(SettingScope level) => level == SettingScope.Global ? "global" : "company";

    /// <summary>The level of a name of the API (<c>company</c>, <c>global</c>); null for another one.</summary>
    public static SettingScope? ParseLevel(string? name) => name?.ToLowerInvariant() switch
    {
        null or "" or "company" => SettingScope.Company,
        "global" => SettingScope.Global,
        _ => null,
    };

    /// <summary>
    /// The kernel and the modules (on in the actor's company) that have settings the actor may change, with the levels the actor may change.
    /// </summary>
    public Task<IReadOnlyList<SettingsModuleDto>> ModulesAsync(CancellationToken ct = default)
    {
        var actor = _host.Actor;
        var manifests = new List<ModuleManifest> { _modules.Kernel };
        manifests.AddRange(actor.CompanyId is { } company ? _modules.On(company) : actor.IsAdmin ? _modules.All : []);

        var list = new List<SettingsModuleDto>();
        foreach (var manifest in manifests)
        {
            var definitions = _store.Choices(manifest.Id);
            if (definitions.Count == 0)
            {
                continue;
            }

            var companyLevel = actor.CompanyId is not null && actor.Has(KernelRights.SettingsManage) && definitions.Any(d => d.Scope == SettingScope.Company);
            var global = actor.IsAdmin;
            if (companyLevel || global)
            {
                var name = manifest.Id == KernelManifest.ModuleId ? Text.T("settings.General.Title") : Text.T(manifest.Module.NameKey);
                list.Add(new SettingsModuleDto(manifest.Id, name, manifest.Id == KernelManifest.ModuleId ? "sliders" : manifest.Module.Icon, companyLevel, global));
            }
        }

        return Task.FromResult<IReadOnlyList<SettingsModuleDto>>(list);
    }

    /// <summary>The settings <paramref name="moduleId"/> declared (<c>kernel</c> for the kernel), in order; none for an unknown module.</summary>
    public Task<IReadOnlyList<SettingDefinition>> DefinitionsAsync(string moduleId, CancellationToken ct = default) =>
        Task.FromResult(_store.Choices(moduleId));

    /// <summary>Whether the actor may change the settings of <paramref name="level"/> at all (not asking about a module).</summary>
    public bool MayChange(SettingScope level)
    {
        var actor = _host.Actor;
        return level == SettingScope.Global ? actor.IsAdmin : actor.CompanyId is not null && actor.Has(KernelRights.SettingsManage);
    }

    /// <summary>The settings of <paramref name="moduleId"/> on <paramref name="level"/> for a form or a client: definitions, values, the installation's values.</summary>
    /// <exception cref="BizException"><c>not_found</c> (no such module or no settings on the level), <c>no_company</c>, <c>forbidden</c>, <c>module_off</c>.</exception>
    public async Task<SettingsFormDto> FormAsync(string moduleId, SettingScope level, CancellationToken ct = default)
    {
        var definitions = Guard(moduleId, level);
        var companyId = level == SettingScope.Company ? _host.Actor.CompanyId : null;
        var own = await _store.LevelAsync(companyId, moduleId, ct);
        var installation = level == SettingScope.Company ? await _store.LevelAsync(null, moduleId, ct) : own;

        var values = definitions.Select(d => Value(d, own.Values.GetValueOrDefault(d.Key), withDefault: level == SettingScope.Global)).ToList();
        var installed = level == SettingScope.Company
            ? definitions.Select(d => Value(d, installation.Values.GetValueOrDefault(d.Key), withDefault: true)).ToList()
            : [];
        var state = _store.StateKeys(moduleId);
        return new SettingsFormDto(moduleId, level, definitions, values, installed, own.Values.Where(v => !state.Contains(v.Key)).Sum(v => v.Value.Revision));
    }

    /// <summary>
    /// Checks and saves the values of <paramref name="moduleId"/> on <paramref name="level"/>. A key not in <see cref="SettingsInput.Values"/>
    /// stays; an empty value takes the company's own value back (company) or goes back to the default (installation); an empty secret keeps
    /// what it had, <see cref="SettingsInput.Clear"/> removes it. With errors nothing is saved.
    /// </summary>
    /// <exception cref="BizException"><c>not_found</c>, <c>no_company</c>, <c>forbidden</c>, <c>module_off</c>.</exception>
    /// <exception cref="BizConflictException">The level changed since the revision the caller saw.</exception>
    public async Task<SettingsSaveResult> SaveAsync(string moduleId, SettingScope level, SettingsInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var definitions = Guard(moduleId, level);
        var companyId = level == SettingScope.Company ? _host.Actor.CompanyId : null;
        var posted = input.Values ?? new Dictionary<string, string?>();
        var clear = new HashSet<string>(input.Clear ?? [], StringComparer.Ordinal);
        var byKey = definitions.ToDictionary(d => d.Key, StringComparer.Ordinal);

        // what MatBiz remembers by itself is no part of the form: a check of a connection meanwhile is no conflict for the one who saves
        var state = _store.StateKeys(moduleId);
        var rows = (await _store.RowsForChangeAsync(companyId, moduleId, ct)).Where(r => !state.Contains(r.Key)).ToList();
        var revision = rows.Sum(r => r.Revision);
        if (input.Revision is { } seen && seen != revision)
        {
            throw new BizConflictException(revision);
        }

        // the values as they would be: what was posted, else what is stored (secrets only as posted: an empty one keeps what it had)
        var byRow = rows.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var merged = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var d in definitions)
        {
            merged[d.Key] = posted.TryGetValue(d.Key, out var value) ? value
                : d.Type == SettingType.Secret ? null
                : byRow.GetValueOrDefault(d.Key)?.Value;
        }

        var errors = new Dictionary<string, SettingErrorDto>(SettingRules.Validate(definitions, merged, level == SettingScope.Company), StringComparer.Ordinal);
        foreach (var key in posted.Keys.Concat(clear).Where(k => !byKey.ContainsKey(k)))
        {
            errors[key] = new SettingErrorDto(SettingRules.Unknown);
        }

        if (errors.Count > 0)
        {
            return new SettingsSaveResult(errors, null);
        }

        var changed = new List<string>();
        foreach (var d in definitions)
        {
            var row = byRow.GetValueOrDefault(d.Key);
            string? next;
            if (d.Type == SettingType.Secret)
            {
                if (clear.Contains(d.Key))
                {
                    next = null;
                }
                else if (SettingRules.Normalize(d, posted.GetValueOrDefault(d.Key)) is { } plain)
                {
                    if (row?.Value is { } stored && _secrets.Unprotect(stored) == plain)
                    {
                        continue;
                    }

                    next = _secrets.Protect(plain);
                }
                else
                {
                    continue;
                }
            }
            else if (posted.ContainsKey(d.Key))
            {
                next = SettingRules.Normalize(d, posted[d.Key]);
            }
            else
            {
                continue;
            }

            if (row is null)
            {
                if (next is null)
                {
                    continue;
                }

                row = new Setting { CompanyId = companyId, ModuleId = moduleId, Key = d.Key, IsSecret = d.Type == SettingType.Secret };
                _db.Add(row);
            }
            else if (row.Value == next)
            {
                continue;
            }

            row.Value = next;
            row.IsSecret = d.Type == SettingType.Secret;
            changed.Add(d.Key);
        }

        if (changed.Count > 0)
        {
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            finally
            {
                _store.Forget(companyId, moduleId);
            }

            await _audit.WriteAsync(ChangedAction, summary: $"{moduleId} ({LevelName(level)}): {string.Join(", ", changed)}", ct: ct);
        }

        return new SettingsSaveResult(new Dictionary<string, SettingErrorDto>(), await FormAsync(moduleId, level, ct));
    }

    /// <summary>The value of <paramref name="key"/> of <paramref name="moduleId"/> that holds in the actor's company (a secret decrypted); null for none.</summary>
    /// <exception cref="BizException"><c>not_found</c>: no such setting.</exception>
    public Task<string?> ResolveAsync(string moduleId, string key, CancellationToken ct = default)
    {
        var definition = _store.Definitions(moduleId).FirstOrDefault(d => d.Key == key)
            ?? throw new BizException("not_found", "settings.Error.NoSetting");
        return _store.ResolveAsync(moduleId, definition, _host.Actor.CompanyId, ct);
    }

    /// <summary>The settings of the level after checking the module and the rights.</summary>
    private List<SettingDefinition> Guard(string moduleId, SettingScope level)
    {
        if (!_store.Exists(moduleId))
        {
            throw new BizException("not_found", "settings.Error.ModuleUnknown");
        }

        var actor = _host.Actor;
        if (level == SettingScope.Company)
        {
            if (actor.CompanyId is null)
            {
                throw new BizException("no_company", "kernel.Error.NoCompany");
            }

            if (!actor.Has(KernelRights.SettingsManage))
            {
                throw new BizException("forbidden", "settings.Error.Forbidden");
            }
        }
        else if (!actor.IsAdmin)
        {
            throw new BizException("forbidden", "settings.Error.Forbidden");
        }

        if (actor.CompanyId is { } company && !_modules.IsOn(moduleId, company))
        {
            throw new BizException(ModuleOff, "modules.Error.Off");
        }

        var definitions = _store.Choices(moduleId).Where(d => level == SettingScope.Global || d.Scope == SettingScope.Company).ToList();
        return definitions.Count > 0 ? definitions : throw new BizException("not_found", "settings.Error.NoSettings");
    }

    private SettingValueDto Value(SettingDefinition d, StoredSetting? stored, bool withDefault)
    {
        var plain = _store.Plain(stored);
        var own = !string.IsNullOrEmpty(plain);
        if (d.Type == SettingType.Secret)
        {
            return new SettingValueDto(d.Key, null, own, own);
        }

        var value = own ? plain : withDefault ? d.Default : null;
        return new SettingValueDto(d.Key, value, !string.IsNullOrEmpty(value), own);
    }
}
