using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Configuration;

namespace MatBiz.Web.Platform;

/// <summary>The settings of one module as they are kept: <c>{data}/config/modules/{module}.json</c>.</summary>
public sealed class ModuleSettingsFile
{
    public Dictionary<string, string?> Global { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The values a tenant changed, by the id of the tenant.</summary>
    public Dictionary<string, Dictionary<string, string?>> Tenants { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// The settings the modules declared (<see cref="SettingDefinition"/>): JSON files (configuration lives in JSON, logic in the database), a global
/// value per setting and, for settings of the scope Tenant, a value per tenant. A value is checked against its definition before anything is written;
/// a secret is kept encrypted and never given back to a form or the API. Every change goes to the audit log.
/// </summary>
public sealed class SettingsService(ModuleRegistry registry, ConfigStore config, SecretProtector secrets, IPlatformContext platform, IAuditLog audit) : ISettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly ConcurrentDictionary<string, ModuleSettingsFile> _cache = new(StringComparer.Ordinal);

    private readonly object _gate = new();

    public IReadOnlyList<SettingDefinition> Definitions(string moduleId)
        => registry.Find(moduleId)?.Description.Settings ?? [];

    public string? Get(string moduleId, string key) => Resolve(moduleId, key, platform.TenantId);

    /// <summary>The effective value in a tenant: the tenant's own, else the global one, else the default.</summary>
    public string? Resolve(string moduleId, string key, long? tenantId)
    {
        var definition = Definitions(moduleId).FirstOrDefault(d => d.Key == key);
        if (definition is null)
        {
            return null;
        }

        var file = Load(moduleId);
        string? raw = null;
        if (definition.Scope == SettingScope.Tenant && tenantId is { } tenant
            && file.Tenants.TryGetValue(tenant.ToString(CultureInfo.InvariantCulture), out var own) && own.TryGetValue(key, out var ownValue))
        {
            raw = ownValue;
        }
        else if (file.Global.TryGetValue(key, out var global))
        {
            raw = global;
        }

        if (raw is null)
        {
            return definition.Default;
        }

        return definition.Type == SettingType.Secret ? secrets.Unprotect(raw) : raw;
    }

    /// <summary>The values for a form: the stored ones of the level (global or a tenant), secrets only as "set" or not.</summary>
    public IReadOnlyDictionary<string, string?> FormValues(string moduleId, long? tenantId)
    {
        var file = Load(moduleId);
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        Dictionary<string, string?>? own = null;
        if (tenantId is { } tenant)
        {
            file.Tenants.TryGetValue(tenant.ToString(CultureInfo.InvariantCulture), out own);
        }

        foreach (var definition in Definitions(moduleId))
        {
            string? value;
            if (tenantId is null)
            {
                value = file.Global.GetValueOrDefault(definition.Key) ?? definition.Default;
            }
            else
            {
                value = own?.GetValueOrDefault(definition.Key);
            }

            result[definition.Key] = definition.Type == SettingType.Secret ? (string.IsNullOrEmpty(value) ? null : "•••") : value;
        }

        return result;
    }

    /// <summary>Whether a tenant has changed a setting (the form shows "eigener Wert").</summary>
    public bool IsOverridden(string moduleId, long tenantId, string key)
        => Load(moduleId).Tenants.TryGetValue(tenantId.ToString(CultureInfo.InvariantCulture), out var own) && own.ContainsKey(key);

    /// <summary>
    /// Checks and saves the values of one level. <paramref name="tenantId"/> null: the global values (all settings); a tenant: only the settings of the scope Tenant,
    /// and an empty value removes the tenant's own value (the global one applies again). A secret that is not posted (or empty on the global level) stays as it is;
    /// <paramref name="clear"/> names secrets to remove. Returns the errors by key; nothing is saved when there is one.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> SaveAsync(
        string moduleId,
        long? tenantId,
        IReadOnlyDictionary<string, string?> posted,
        IReadOnlySet<string> clear,
        CancellationToken ct = default)
    {
        var definitions = Definitions(moduleId).Where(d => tenantId is null || d.Scope == SettingScope.Tenant).ToList();
        var errors = Validate(definitions, posted, tenantId is not null);
        if (errors.Count > 0)
        {
            return errors;
        }

        var changed = new List<string>();
        lock (_gate)
        {
            var file = Load(moduleId);
            var level = tenantId is { } tenant
                ? file.Tenants.TryGetValue(tenant.ToString(CultureInfo.InvariantCulture), out var own) ? own : file.Tenants[tenant.ToString(CultureInfo.InvariantCulture)] = new(StringComparer.Ordinal)
                : file.Global;

            foreach (var definition in definitions)
            {
                posted.TryGetValue(definition.Key, out var value);
                value = Normalize(definition, value);
                var before = level.GetValueOrDefault(definition.Key);

                if (definition.Type == SettingType.Secret)
                {
                    if (clear.Contains(definition.Key))
                    {
                        if (level.Remove(definition.Key))
                        {
                            changed.Add(definition.Key);
                        }
                    }
                    else if (!string.IsNullOrEmpty(value))
                    {
                        level[definition.Key] = secrets.Protect(value);
                        changed.Add(definition.Key);
                    }

                    continue;
                }

                if (tenantId is not null && string.IsNullOrEmpty(value))
                {
                    if (level.Remove(definition.Key))
                    {
                        changed.Add(definition.Key);
                    }

                    continue;
                }

                if (before != value)
                {
                    level[definition.Key] = value;
                    changed.Add(definition.Key);
                }
            }

            Write(moduleId, file);
        }

        if (changed.Count > 0)
        {
            var where = tenantId is null ? "global" : "Mandant " + tenantId.Value.ToString(CultureInfo.InvariantCulture);
            await audit.WriteAsync("settings.changed", "Module", null, $"{moduleId} ({where}): {string.Join(", ", changed)}", ct);
        }

        return new Dictionary<string, string>();
    }

    /// <summary>The checks of the definitions; a field hidden by its condition is not required.</summary>
    public static Dictionary<string, string> Validate(IReadOnlyList<SettingDefinition> definitions, IReadOnlyDictionary<string, string?> posted, bool tenantLevel)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in definitions)
        {
            posted.TryGetValue(d.Key, out var raw);
            var value = Normalize(d, raw);
            var visible = d.ShowIf is null || string.Equals(Normalize(definitions.First(x => x.Key == d.ShowIf), posted.GetValueOrDefault(d.ShowIf)), d.ShowValue, StringComparison.OrdinalIgnoreCase);

            if (string.IsNullOrEmpty(value))
            {
                // On the level of a tenant an empty value means "the global value"; a secret that is empty keeps what it had.
                if (d.Required && visible && !tenantLevel && d.Type != SettingType.Secret)
                {
                    errors[d.Key] = $"{d.Label} ist ein Pflichtfeld.";
                }

                continue;
            }

            var problem = d.Type switch
            {
                SettingType.Number => CheckNumber(d, value),
                SettingType.Bool => value is "true" or "false" ? null : "Ja oder Nein.",
                SettingType.Select => d.Options.Any(o => o.Value == value) ? null : "Bitte wähle einen der Werte.",
                SettingType.Url => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? null : "Bitte gib eine Adresse mit http:// oder https:// ein.",
                SettingType.Email => value.Contains('@', StringComparison.Ordinal) && !value.Contains(' ', StringComparison.Ordinal) ? null : "Das ist keine gültige E-Mail-Adresse.",
                _ => CheckLength(d, value),
            };
            if (problem is null && d.Pattern is not null && !Regex.IsMatch(value, d.Pattern, RegexOptions.None, TimeSpan.FromMilliseconds(200)))
            {
                problem = "Das Format stimmt nicht.";
            }

            if (problem is not null)
            {
                errors[d.Key] = problem;
            }
        }

        return errors;
    }

    private static string? CheckNumber(SettingDefinition d, string value)
    {
        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
        {
            return "Bitte gib eine Zahl ein.";
        }

        if (d.Min is { } min && number < min)
        {
            return $"Mindestens {min.ToString(CultureInfo.GetCultureInfo("de-DE"))}.";
        }

        return d.Max is { } max && number > max ? $"Höchstens {max.ToString(CultureInfo.GetCultureInfo("de-DE"))}." : null;
    }

    private static string? CheckLength(SettingDefinition d, string value)
    {
        if (d.Min is { } min && value.Length < min)
        {
            return $"Mindestens {min} Zeichen.";
        }

        return d.Max is { } max && value.Length > max ? $"Höchstens {max} Zeichen." : null;
    }

    private static string? Normalize(SettingDefinition d, string? value)
    {
        var trimmed = d.Type is SettingType.Textarea or SettingType.Secret ? value : value?.Trim();
        if (d.Type == SettingType.Bool)
        {
            // A checkbox posts "true" (and the hidden "false"); "on" from a plain checkbox counts too.
            return trimmed is null ? null : trimmed.Split(',').Any(v => v is "true" or "on") ? "true" : "false";
        }

        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private ModuleSettingsFile Load(string moduleId)
        => _cache.GetOrAdd(moduleId, id =>
        {
            var path = PathOf(id);
            if (!File.Exists(path))
            {
                return new ModuleSettingsFile();
            }

            try
            {
                return JsonSerializer.Deserialize<ModuleSettingsFile>(File.ReadAllText(path)) ?? new ModuleSettingsFile();
            }
            catch (JsonException)
            {
                File.Copy(path, path + ".damaged", overwrite: true);
                return new ModuleSettingsFile();
            }
        });

    private void Write(string moduleId, ModuleSettingsFile file)
    {
        var path = PathOf(moduleId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(file, Json), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
        _cache[moduleId] = file;
    }

    private string PathOf(string moduleId) => Path.Combine(config.DataDir, "config", "modules", moduleId + ".json");
}
