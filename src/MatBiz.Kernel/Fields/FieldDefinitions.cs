using MatBiz.Kernel.Modules;

namespace MatBiz.Kernel.Fields;

/// <summary>A kind of record that carries custom fields (<c>CustomFields(…)</c> in the manifest); the module stores the values (<see cref="IHasCustomValues"/>).</summary>
/// <param name="Type">The kind of record, with the prefix of the module (<c>contacts.contact</c>).</param>
/// <param name="LabelKey">The text key of its name (<c>contacts.fields.Contact</c>).</param>
/// <param name="ModuleId">The module.</param>
public sealed record FieldTargetDefinition(string Type, string LabelKey, string ModuleId);

/// <summary>
/// A value list a module brings (<c>Lookup(…)</c> in the manifest, <c>contacts.industry</c>) with the values a company starts with: the first
/// time the list is read in a company, they are laid out in the company's language; from then on the list belongs to the company.
/// </summary>
/// <param name="Key">The key of the list, with the prefix of the module.</param>
/// <param name="LabelKey">The text key of its name.</param>
/// <param name="Defaults">The values a company starts with, in their order.</param>
/// <param name="ModuleId">The module.</param>
public sealed record LookupDefinition(string Key, string LabelKey, IReadOnlyList<LookupSeed> Defaults, string ModuleId);

/// <summary>A value a list starts with.</summary>
/// <param name="Key">Its key (fixed).</param>
/// <param name="LabelKey">The text key of its label, laid out in the company's language.</param>
/// <param name="Color">A colour (<c>#rrggbb</c>); null for none.</param>
public sealed record LookupSeed(string Key, string LabelKey, string? Color = null);

/// <summary>The declarations of K-10 in a module's manifest, through <see cref="ModuleBuilder.Add{T}"/>.</summary>
public static class FieldManifest
{
    /// <summary>
    /// A kind of record of the module that carries custom fields: the administration defines them on <c>/Settings/Fields</c>, the module
    /// keeps the values in its column <c>CustomValues</c> and checks them through <see cref="ICustomFields"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The type does not begin with the module's id and a dot.</exception>
    public static ModuleBuilder CustomFields(this ModuleBuilder module, string type, string labelKey)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(labelKey);
        Prefixed(module, type, "kind of record");
        return module.Add(new FieldTargetDefinition(type, labelKey, module.ModuleId));
    }

    /// <summary>A value list of the module and the values a company starts with.</summary>
    /// <exception cref="ArgumentException">The key does not begin with the module's id and a dot, or a value's key is no key.</exception>
    public static ModuleBuilder Lookup(this ModuleBuilder module, string key, string labelKey, params LookupSeed[] defaults)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(labelKey);
        ArgumentNullException.ThrowIfNull(defaults);
        Prefixed(module, key, "value list");
        foreach (var seed in defaults)
        {
            if (!LookupService.KeyPattern().IsMatch(seed.Key))
            {
                throw new ArgumentException($"Module '{module.ModuleId}': the value '{seed.Key}' of the list '{key}' is no key (lower case, digits, - and _).", nameof(defaults));
            }
        }

        if (defaults.GroupBy(d => d.Key, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new ArgumentException($"Module '{module.ModuleId}': the list '{key}' has the value '{twice.Key}' twice.", nameof(defaults));
        }

        return module.Add(new LookupDefinition(key, labelKey, defaults, module.ModuleId));
    }

    private static void Prefixed(ModuleBuilder module, string key, string what)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var prefix = module.ModuleId + ".";
        if (!key.StartsWith(prefix, StringComparison.Ordinal) || key.Length == prefix.Length || key.Length > LookupEntry.ListKeyLength)
        {
            throw new ArgumentException($"Module '{module.ModuleId}': the {what} '{key}' must begin with '{prefix}' (at most {LookupEntry.ListKeyLength} characters).", nameof(key));
        }
    }
}
