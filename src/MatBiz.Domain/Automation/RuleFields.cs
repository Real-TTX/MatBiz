using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace MatBiz.Domain.Automation;

/// <summary>One simple field of an event: its text as a template shows it, and the number or yes/no behind it for a condition.</summary>
/// <param name="Text">The text in the language of the company (<c>1500,5</c>, <c>ja</c>).</param>
/// <param name="Number">The number of a numeric field; null for another.</param>
/// <param name="Flag">The value of a yes/no field; null for another.</param>
public sealed record RuleField(string Text, decimal? Number = null, bool? Flag = null);

/// <summary>
/// The simple fields of an event (port of generation 2's <c>WorkflowRunner.Fields</c>): every text, number and yes/no at the top of the payload
/// by its name (case does not matter), and <c>type</c>, the type of the event. Numbers are written in the language of the company (<c>1500,5</c>
/// in German, <c>1500.5</c> in English), yes/no as <c>ja</c>/<c>nein</c> or <c>yes</c>/<c>no</c>. Lists, objects and <c>null</c> are no fields:
/// a template keeps their placeholder.
/// </summary>
public sealed class RuleFields : IReadOnlyDictionary<string, string>
{
    /// <summary>The name of the field with the type of the event.</summary>
    public const string TypeField = "type";

    private readonly Dictionary<string, RuleField> _fields;

    private RuleFields(Dictionary<string, RuleField> fields, string language)
    {
        _fields = fields;
        Language = language;
    }

    /// <summary>The language the fields are written in and a condition reads its numbers in (<c>de</c>, <c>en</c>).</summary>
    public string Language { get; }

    /// <summary>The fields of an event of <paramref name="type"/> with the payload <paramref name="data"/>, written in <paramref name="language"/> (<c>de</c>, <c>en</c>).</summary>
    public static RuleFields Of(string type, JsonElement data, string? language)
    {
        ArgumentNullException.ThrowIfNull(type);
        var culture = CultureOf(language);
        var english = culture.TwoLetterISOLanguageName == "en";
        var code = english ? "en" : "de";
        var fields = new Dictionary<string, RuleField>(StringComparer.OrdinalIgnoreCase) { [TypeField] = new RuleField(type) };
        if (data.ValueKind != JsonValueKind.Object)
        {
            return new RuleFields(fields, code);
        }

        foreach (var p in data.EnumerateObject())
        {
            RuleField? field = p.Value.ValueKind switch
            {
                JsonValueKind.String => new RuleField(p.Value.GetString() ?? string.Empty),
                JsonValueKind.Number => p.Value.TryGetDecimal(out var d) ? new RuleField(d.ToString(culture), d) : new RuleField(p.Value.GetRawText()),
                JsonValueKind.True => new RuleField(english ? "yes" : "ja", Flag: true),
                JsonValueKind.False => new RuleField(english ? "no" : "nein", Flag: false),
                _ => null,
            };
            if (field is not null && !string.Equals(p.Name, TypeField, StringComparison.OrdinalIgnoreCase))
            {
                fields[p.Name] = field;
            }
        }

        return new RuleFields(fields, code);
    }

    /// <summary>The fields of a payload given as JSON text (<c>{}</c> for none).</summary>
    public static RuleFields Of(string type, string? json, string? language)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return Of(type, document.RootElement, language);
    }

    /// <summary>The culture numbers are written in: German unless the language is English.</summary>
    public static CultureInfo CultureOf(string? language) =>
        CultureInfo.GetCultureInfo(string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "de-DE");

    /// <summary>The field <paramref name="name"/> with its number or yes/no; null when the event has none.</summary>
    public RuleField? Field(string name) => _fields.GetValueOrDefault(name);

    public string this[string key] => _fields[key].Text;

    public IEnumerable<string> Keys => _fields.Keys;

    public IEnumerable<string> Values => _fields.Values.Select(f => f.Text);

    public int Count => _fields.Count;

    public bool ContainsKey(string key) => _fields.ContainsKey(key);

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value)
    {
        if (_fields.TryGetValue(key, out var field))
        {
            value = field.Text;
            return true;
        }

        value = null;
        return false;
    }

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() =>
        _fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value.Text)).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
