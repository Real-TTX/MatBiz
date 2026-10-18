using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace MatBiz.Sdk.Contracts;

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Lookups (value lists) and custom fields: the platform keeps them per tenant, the modules declare which exist and store the values in their records.
// ---------------------------------------------------------------------------------------------------------------------------------------------

/// <summary>A value list a module brings (<c>crm.industry</c>), with the values a new tenant starts with; the administration adds and renames values.</summary>
public sealed record LookupDefinition(string Key, string Label, IReadOnlyList<LookupSeed> Defaults, string ModuleId);

public sealed record LookupSeed(string Key, string Label);

/// <summary>A kind of record that can carry custom fields (<c>crm.customer</c>); the module stores the values (<see cref="ICustomFields"/>).</summary>
public sealed record FieldTargetDefinition(string Type, string Label, string ModuleId);

/// <summary>A value of a list: the key is stored, the label is shown. An inactive value is not offered any more but still shown where it is used.</summary>
public sealed record LookupValue(string Key, string Label, bool Active = true, string? Color = null, int SortOrder = 0);

/// <summary>The value lists of the active tenant.</summary>
public interface ILookups
{
    /// <summary>The values of a list, in their order (only the active ones unless <paramref name="includeInactive"/>).</summary>
    Task<IReadOnlyList<LookupValue>> ValuesAsync(string list, bool includeInactive = false, CancellationToken ct = default);

    /// <summary>The label of a key (the key itself when the value is unknown).</summary>
    async Task<string?> LabelAsync(string list, string? key, CancellationToken ct = default)
        => key is null ? null : (await ValuesAsync(list, true, ct)).FirstOrDefault(v => v.Key == key)?.Label ?? key;
}

public enum CustomFieldType
{
    Text,
    LongText,
    Number,
    Date,
    Bool,
    Select,
    MultiSelect,
    Reference,
}

/// <summary>A custom field the administration defined for a kind of record.</summary>
public sealed record CustomFieldDefinition(string Key, string Label, CustomFieldType Type, string? Section, int SortOrder, bool Required, string? LookupKey,
    string? ReferenceType, string? Hint, bool Active = true);

/// <summary>A value as it is shown: the label of the field, the text, a link (a reference, or nothing).</summary>
public sealed record CustomFieldDisplay(string? Section, string Label, string Text, string? Href);

/// <summary>The checked values: the JSON to store (null when there is no value at all) or the errors by field key.</summary>
public sealed record CustomFieldResult(string? Json, IReadOnlyDictionary<string, string> Errors)
{
    public bool Succeeded => Errors.Count == 0;
}

/// <summary>A field of a form, with its current text and its choices.</summary>
public sealed record CustomFieldInput(CustomFieldDefinition Field, string Value, string? ReferenceLabel, IReadOnlyList<LookupValue> Choices, string? Error);

/// <summary>The model of the partial <c>_CustomFields</c>: the fields of a form in their sections.</summary>
public sealed record CustomFieldForm(string RecordType, IReadOnlyList<CustomFieldInput> Fields)
{
    public bool IsEmpty => Fields.Count == 0;
}

/// <summary>
/// The custom fields of the active tenant. The module keeps the values as JSON (a jsonb column of its record): text and dates as strings
/// (<c>yyyy-MM-dd</c>), numbers as numbers, yes/no as booleans, a choice as the key of the value, several choices as an array of keys and a reference as
/// <c>{"id": 42, "label": "Name"}</c>. Fields that are switched off keep their values.
/// </summary>
public interface ICustomFields
{
    Task<IReadOnlyList<CustomFieldDefinition>> FieldsAsync(string recordType, bool includeInactive = false, CancellationToken ct = default);

    /// <summary>Checks posted values (key → texts; a reference posts its id) against the fields and merges them into <paramref name="previousJson"/>.</summary>
    Task<CustomFieldResult> ValidateAsync(string recordType, IReadOnlyDictionary<string, string[]> input, string? previousJson, CancellationToken ct = default);

    /// <summary>The fields of a form with their values: from the record, or what was posted when the form comes back with errors.</summary>
    Task<CustomFieldForm> FormAsync(string recordType, string? json, IReadOnlyDictionary<string, string[]>? posted = null, IReadOnlyDictionary<string, string>? errors = null,
        CancellationToken ct = default);

    /// <summary>The values of a record as they are shown (only fields with a value).</summary>
    Task<IReadOnlyList<CustomFieldDisplay>> DisplayAsync(string recordType, string? json, CancellationToken ct = default);
}

/// <summary>Reads the custom fields of a posted form: their names are <c>cf.{key}</c>, a reference adds <c>cf.{key}.label</c>.</summary>
public static class CustomFieldPost
{
    public const string Prefix = "cf.";

    public static Dictionary<string, string[]> Read(IFormCollection form)
    {
        var values = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (name, value) in form)
        {
            if (name.StartsWith(Prefix, StringComparison.Ordinal))
            {
                values[name[Prefix.Length..]] = [.. value.Where(v => v is not null).Select(v => v!)];
            }
        }

        return values;
    }

    /// <summary>The custom fields of an API request: <c>{"customFields": {"industry": "it", "tags": ["a", "b"], "partner": {"id": 4, "label": "…"}}}</c>.</summary>
    public static Dictionary<string, string[]> Read(JsonElement? json)
    {
        var values = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (json is not { ValueKind: JsonValueKind.Object } obj)
        {
            return values;
        }

        foreach (var p in obj.EnumerateObject())
        {
            switch (p.Value.ValueKind)
            {
                case JsonValueKind.Array:
                    values[p.Name] = [.. p.Value.EnumerateArray().Select(Text).OfType<string>()];
                    break;
                case JsonValueKind.Object:
                    values[p.Name] = p.Value.TryGetProperty("id", out var id) ? [Text(id) ?? ""] : [];
                    if (p.Value.TryGetProperty("label", out var label) && Text(label) is { } text)
                    {
                        values[p.Name + ".label"] = [text];
                    }

                    break;
                case JsonValueKind.Null or JsonValueKind.Undefined:
                    values[p.Name] = [];
                    break;
                default:
                    values[p.Name] = Text(p.Value) is { } t ? [t] : [];
                    break;
            }
        }

        return values;
    }

    private static string? Text(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null,
    };

    /// <summary>The stored JSON as an element for an API answer or an event (null without values).</summary>
    public static JsonElement? Element(string? json) => string.IsNullOrEmpty(json) ? null : JsonDocument.Parse(json).RootElement.Clone();
}
