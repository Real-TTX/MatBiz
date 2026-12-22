using System.Text.Json;

namespace MatBiz.Contracts.Fields;

/// <summary>
/// The custom fields in the API and in events: a module gives its stored values out as <c>customFields</c> (<see cref="Element"/>) and takes
/// them in the same shape (<see cref="Read"/>): <c>{"industry": "it", "tags": ["a", "b"], "partner": {"id": "…", "label": "…"}}</c>.
/// </summary>
public static class CustomFieldJson
{
    /// <summary>The suffix of the label of a reference in the input (<c>partner.label</c>).</summary>
    public const string LabelSuffix = ".label";

    /// <summary>
    /// The values of a request as the checks take them (key → texts): a number or a yes/no as its text, an array as several texts, a
    /// reference as its id with its label under <c>&lt;key&gt;.label</c>, <c>null</c> as no value (the field is cleared). A field that is not in
    /// the object is not in the result, so it keeps its value.
    /// </summary>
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
                    values[p.Name] = p.Value.TryGetProperty("id", out var id) && Text(id) is { } idText ? [idText] : [];
                    if (p.Value.TryGetProperty("label", out var label) && Text(label) is { } text)
                    {
                        values[p.Name + LabelSuffix] = [text];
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

    /// <summary>The stored JSON as an element for an API answer or an event; null without values (or when it is no JSON object).</summary>
    public static JsonElement? Element(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null,
    };
}
