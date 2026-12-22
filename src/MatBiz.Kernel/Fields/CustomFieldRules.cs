using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Contracts.Fields;

namespace MatBiz.Kernel.Fields;

/// <summary>
/// The checks of custom values (port of <c>CustomFields.ValidateAsync</c> of generation 2) as a pure function: the same for a form and the API.
/// In go the fields, the posted texts by key (a reference posts its id and its label under <c>&lt;key&gt;.label</c>), the stored JSON and the
/// value lists of the choices; out comes the JSON to store or the errors by key (text keys of <c>fields.*</c>).
/// </summary>
public static class CustomFieldRules
{
    /// <summary>The longest text.</summary>
    public const int MaxText = 500;

    /// <summary>The longest long text.</summary>
    public const int MaxLongText = 4000;

    /// <summary>The longest label of a reference.</summary>
    public const int MaxReferenceLabel = 200;

    private static readonly string[] DateFormats = ["yyyy-MM-dd", "d.M.yyyy"];

    /// <summary>
    /// Checks <paramref name="input"/> against the active <paramref name="fields"/> and merges it into <paramref name="previousJson"/>. Rules: a
    /// required field needs a value; a text at most <see cref="MaxText"/>, a long text at most <see cref="MaxLongText"/> characters; a number;
    /// a date (<c>yyyy-MM-dd</c> or <c>d.M.yyyy</c>); a choice only from its list (a value that is switched off only when the record had it);
    /// a reference with the id of a record. A field that is not in <paramref name="input"/> keeps its value; fields that are switched off and
    /// values of unknown keys stay as they are.
    /// </summary>
    /// <param name="fields">The fields of the kind of record (inactive ones are skipped).</param>
    /// <param name="input">The posted texts by key; several texts for several choices (or one text with commas).</param>
    /// <param name="previousJson">The values the record has now.</param>
    /// <param name="lists">The values of the lists of the choices, by the key of the list (inactive ones included).</param>
    public static CustomFieldResult Validate(
        IReadOnlyList<CustomFieldDto> fields,
        IReadOnlyDictionary<string, string[]> input,
        string? previousJson,
        IReadOnlyDictionary<string, IReadOnlyList<LookupValueDto>> lists)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(lists);
        var previous = Parse(previousJson);
        var result = Parse(previousJson);
        var errors = new Dictionary<string, CustomFieldError>(StringComparer.Ordinal);
        foreach (var f in fields.Where(f => f.Active))
        {
            if (!input.TryGetValue(f.Key, out var posted))
            {
                // not sent (an API call that changes other fields): the value stays; a new required field must still be filled
                if (f.Required && result[f.Key] is null)
                {
                    errors[f.Key] = Error("fields.Error.Required", f.Label);
                }

                continue;
            }

            var texts = posted.Select(p => p?.Trim() ?? string.Empty).Where(p => p.Length > 0).ToList();
            if (f.Type == CustomFieldType.MultiSelect)
            {
                texts = [.. texts.SelectMany(t => t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct(StringComparer.Ordinal)];
            }

            if (f.Type == CustomFieldType.Bool)
            {
                // a switch posts "true" and its hidden "false", or only "false"
                result[f.Key] = texts.FirstOrDefault() is { } first && IsYes(first);
                continue;
            }

            if (texts.Count == 0)
            {
                result.Remove(f.Key);
                if (f.Required)
                {
                    errors[f.Key] = Error("fields.Error.Required", f.Label);
                }

                continue;
            }

            var text = texts[0];
            switch (f.Type)
            {
                case CustomFieldType.Text when text.Length > MaxText:
                    errors[f.Key] = Error("fields.Error.TooLong", f.Label, MaxText.ToString(CultureInfo.InvariantCulture));
                    break;
                case CustomFieldType.LongText when text.Length > MaxLongText:
                    errors[f.Key] = Error("fields.Error.TooLong", f.Label, MaxLongText.ToString(CultureInfo.InvariantCulture));
                    break;
                case CustomFieldType.Text or CustomFieldType.LongText:
                    result[f.Key] = text;
                    break;
                case CustomFieldType.Number:
                    if (TryNumber(text, out var number))
                    {
                        result[f.Key] = number;
                    }
                    else
                    {
                        errors[f.Key] = Error("fields.Error.Number", f.Label);
                    }

                    break;
                case CustomFieldType.Date:
                    if (TryDate(text, out var date))
                    {
                        result[f.Key] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        errors[f.Key] = Error("fields.Error.Date", f.Label);
                    }

                    break;
                case CustomFieldType.Select or CustomFieldType.MultiSelect:
                    var values = f.LookupKey is not null && lists.TryGetValue(f.LookupKey, out var list) ? list : [];
                    var had = Keys(previous[f.Key]);
                    if (texts.FirstOrDefault(t => !values.Any(v => v.Key == t && (v.Active || had.Contains(t)))) is { } unknown)
                    {
                        errors[f.Key] = Error("fields.Error.NotInList", unknown, f.Label);
                    }
                    else if (f.Type == CustomFieldType.Select)
                    {
                        result[f.Key] = text;
                    }
                    else
                    {
                        result[f.Key] = new JsonArray([.. texts.Select(t => (JsonNode?)JsonValue.Create(t))]);
                    }

                    break;
                case CustomFieldType.Reference:
                    if (!Guid.TryParse(text, out var id) || id == Guid.Empty)
                    {
                        errors[f.Key] = Error("fields.Error.Reference", f.Label);
                        break;
                    }

                    var label = input.TryGetValue(f.Key + CustomFieldJson.LabelSuffix, out var labels) ? labels.FirstOrDefault()?.Trim() : null;
                    if (string.IsNullOrEmpty(label) && previous[f.Key] is JsonObject before && ReferenceId(before) == id)
                    {
                        label = before["label"]?.ToString();
                    }

                    label ??= string.Empty;
                    result[f.Key] = new JsonObject
                    {
                        ["id"] = id.ToString("D"),
                        ["label"] = label.Length > MaxReferenceLabel ? label[..MaxReferenceLabel] : label,
                    };
                    break;
            }
        }

        return errors.Count > 0
            ? new CustomFieldResult(null, errors)
            : new CustomFieldResult(result.Count == 0 ? null : result.ToJsonString(), errors);
    }

    /// <summary>A number as a person or the API writes it: <c>1234.5</c>, <c>1234,5</c>, <c>1.234,5</c>, <c>1,234.5</c>, <c>-3</c>.</summary>
    public static bool TryNumber(string? text, out decimal value)
    {
        value = 0;
        var t = text?.Trim().Replace(" ", string.Empty, StringComparison.Ordinal).Replace("\u00a0", string.Empty, StringComparison.Ordinal);
        if (string.IsNullOrEmpty(t))
        {
            return false;
        }

        var comma = t.LastIndexOf(',');
        var dot = t.LastIndexOf('.');
        if (comma >= 0 && dot >= 0)
        {
            // the later sign is the decimal one, the other separates thousands
            t = comma > dot ? t.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.') : t.Replace(",", string.Empty, StringComparison.Ordinal);
        }
        else if (comma >= 0)
        {
            if (t.Count(c => c == ',') > 1)
            {
                return false;
            }

            t = t.Replace(',', '.');
        }

        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>A day as <c>yyyy-MM-dd</c> or <c>d.M.yyyy</c>.</summary>
    public static bool TryDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text?.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>The stored values as an object; empty for nothing or for what is no JSON object.</summary>
    internal static JsonObject Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(json) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The keys of a stored choice (one key or an array of keys).</summary>
    internal static HashSet<string> Keys(JsonNode? node) => node switch
    {
        null => new HashSet<string>(StringComparer.Ordinal),
        JsonArray array => new HashSet<string>(array.Select(a => a?.ToString() ?? string.Empty), StringComparer.Ordinal),
        JsonValue value => new HashSet<string>([value.ToString()], StringComparer.Ordinal),
        _ => new HashSet<string>(StringComparer.Ordinal),
    };

    /// <summary>The id of a stored reference; null when it has none.</summary>
    internal static Guid? ReferenceId(JsonObject reference) =>
        Guid.TryParse(reference["id"]?.ToString(), out var id) ? id : null;

    /// <summary>Whether a posted yes/no says yes.</summary>
    internal static bool IsYes(string text) => text is "true" or "on" or "1" or "True";

    private static CustomFieldError Error(string key, params string[] args) => new(key, args);
}
