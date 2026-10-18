using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Platform;

/// <summary>
/// The value lists of the active tenant (<see cref="ILookups"/>). A list a module declared starts with the module's values the first time it is read in a
/// tenant; from then on the administration owns it (rename, reorder, switch off, add). A value in use is switched off, never deleted.
/// </summary>
public sealed partial class Lookups(IDbContextFactory<PlatformDbContext> factory, ModuleRegistry registry, IPlatformContext platform) : ILookups
{
    public async Task<IReadOnlyList<LookupValue>> ValuesAsync(string list, bool includeInactive = false, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await EntriesAsync(db, list, ct);
        return [.. rows.Where(r => includeInactive || r.Active).OrderBy(r => r.SortOrder).ThenBy(r => r.Label)
            .Select(r => new LookupValue(r.Key, r.Label, r.Active, r.Color, r.SortOrder))];
    }

    /// <summary>The rows of a list in the tenant, seeded from the module's defaults when the list has none yet.</summary>
    internal async Task<List<LookupEntry>> EntriesAsync(PlatformDbContext db, string list, CancellationToken ct)
    {
        var rows = await db.LookupEntry.Where(e => e.ListKey == list).ToListAsync(ct);
        if (rows.Count > 0 || platform.TenantId is null || registry.Lookup(list) is not { Defaults.Count: > 0 } definition)
        {
            return rows;
        }

        // Seeding a tenant's list once; a parallel request that seeded it first wins (the unique index refuses the second).
        rows = [.. definition.Defaults.Select((d, i) => new LookupEntry { ListKey = list, Key = d.Key, Label = d.Label, SortOrder = (i + 1) * 10 })];
        db.LookupEntry.AddRange(rows);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            rows = await db.LookupEntry.Where(e => e.ListKey == list).ToListAsync(ct);
        }

        return rows;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,59}$")]
    public static partial Regex KeyPattern();

    /// <summary>A key from a label: lower case, umlauts spelt out, other characters as hyphens.</summary>
    public static string KeyOf(string label)
    {
        var text = label.Trim().ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        var key = Regex.Replace(text, "[^a-z0-9]+", "-").Trim('-');
        return key.Length == 0 ? "wert" : key.Length > 60 ? key[..60].TrimEnd('-') : key;
    }
}

/// <summary>
/// The custom fields of the active tenant (<see cref="ICustomFields"/>): the definitions live in the platform, the values in the record of the module (JSON).
/// The checks are the same for a form and the API: required, length, numbers, dates, a choice only from the list, a reference with an id.
/// </summary>
public sealed class CustomFields(IDbContextFactory<PlatformDbContext> factory, ILookups lookups, IRecordLinks links) : ICustomFields
{
    public const int MaxText = 500;
    public const int MaxLongText = 4000;

    public async Task<IReadOnlyList<CustomFieldDefinition>> FieldsAsync(string recordType, bool includeInactive = false, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return [.. (await db.CustomField.AsNoTracking().Where(f => f.RecordType == recordType && (includeInactive || f.Active)).ToListAsync(ct))
            .OrderBy(f => f.Section is null).ThenBy(f => f.Section).ThenBy(f => f.SortOrder).ThenBy(f => f.Label)
            .Select(f => new CustomFieldDefinition(f.Key, f.Label, f.Type, f.Section, f.SortOrder, f.Required, f.LookupKey, f.ReferenceType, f.Hint, f.Active))];
    }

    public async Task<CustomFieldResult> ValidateAsync(string recordType, IReadOnlyDictionary<string, string[]> input, string? previousJson, CancellationToken ct = default)
    {
        var fields = await FieldsAsync(recordType, false, ct);
        var result = Parse(previousJson);
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in fields)
        {
            if (!input.TryGetValue(f.Key, out var posted))
            {
                // Not sent (an API call that changes other fields): the value stays; a new required field must still be filled.
                if (f.Required && result[f.Key] is null)
                {
                    errors[f.Key] = $"„{f.Label}“ ist ein Pflichtfeld.";
                }

                continue;
            }

            var texts = posted.Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (f.Type == CustomFieldType.MultiSelect)
            {
                texts = [.. texts.SelectMany(t => t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct()];
            }

            if (f.Type == CustomFieldType.Bool)
            {
                result[f.Key] = texts.FirstOrDefault() is "true" or "on" or "1";
                continue;
            }

            if (texts.Count == 0)
            {
                result.Remove(f.Key);
                if (f.Required)
                {
                    errors[f.Key] = $"„{f.Label}“ ist ein Pflichtfeld.";
                }

                continue;
            }

            var text = texts[0];
            switch (f.Type)
            {
                case CustomFieldType.Text when text.Length > MaxText:
                case CustomFieldType.LongText when text.Length > MaxLongText:
                    errors[f.Key] = $"„{f.Label}“ ist zu lang (höchstens {(f.Type == CustomFieldType.Text ? MaxText : MaxLongText)} Zeichen).";
                    break;
                case CustomFieldType.Text or CustomFieldType.LongText:
                    result[f.Key] = text;
                    break;
                case CustomFieldType.Number:
                    if (ImportValue.TryDecimal(text, out var number) && number is { } n)
                    {
                        result[f.Key] = n;
                    }
                    else
                    {
                        errors[f.Key] = $"„{f.Label}“ ist keine Zahl.";
                    }

                    break;
                case CustomFieldType.Date:
                    if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                        || DateOnly.TryParseExact(text, "d.M.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    {
                        result[f.Key] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        errors[f.Key] = $"„{f.Label}“ ist kein Datum.";
                    }

                    break;
                case CustomFieldType.Select or CustomFieldType.MultiSelect:
                    var known = f.LookupKey is null ? [] : (await lookups.ValuesAsync(f.LookupKey, true, ct)).Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
                    if (texts.FirstOrDefault(t => !known.Contains(t)) is { } unknown)
                    {
                        errors[f.Key] = $"„{unknown}“ steht nicht in der Liste von „{f.Label}“.";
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
                    var label = input.TryGetValue(f.Key + ".label", out var labels) ? labels.FirstOrDefault()?.Trim() : null;
                    if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                    {
                        errors[f.Key] = $"Bitte wähle „{f.Label}“ aus der Liste.";
                    }
                    else
                    {
                        result[f.Key] = new JsonObject { ["id"] = id, ["label"] = string.IsNullOrEmpty(label) ? $"#{id}" : label.Length > 200 ? label[..200] : label };
                    }

                    break;
            }
        }

        // A reference whose search text was emptied clears it; one whose text was typed without a choice is an error (handled above by the missing id).
        return errors.Count > 0 ? new CustomFieldResult(null, errors) : new CustomFieldResult(result.Count == 0 ? null : result.ToJsonString(), errors);
    }

    public async Task<CustomFieldForm> FormAsync(string recordType, string? json, IReadOnlyDictionary<string, string[]>? posted = null, IReadOnlyDictionary<string, string>? errors = null,
        CancellationToken ct = default)
    {
        var fields = await FieldsAsync(recordType, false, ct);
        var values = Parse(json);
        var inputs = new List<CustomFieldInput>();
        foreach (var f in fields)
        {
            string value;
            string? referenceLabel = null;
            if (posted is not null && posted.TryGetValue(f.Key, out var sent))
            {
                value = string.Join(", ", sent.Where(s => s.Length > 0).Take(f.Type == CustomFieldType.Bool ? 1 : int.MaxValue));
                referenceLabel = posted.TryGetValue(f.Key + ".label", out var l) ? l.FirstOrDefault() : null;
            }
            else
            {
                var node = values[f.Key];
                value = node switch
                {
                    null => "",
                    JsonArray array => string.Join(", ", array.Select(a => a?.ToString())),
                    JsonObject reference => reference["id"]?.ToString() ?? "",
                    JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
                    JsonValue v when v.TryGetValue<decimal>(out var d) => d.ToString("0.############", CultureInfo.InvariantCulture),
                    _ => node.ToString(),
                };
                referenceLabel = (node as JsonObject)?["label"]?.ToString();
            }

            IReadOnlyList<LookupValue> choices = [];
            if (f.LookupKey is not null && f.Type is CustomFieldType.Select or CustomFieldType.MultiSelect)
            {
                var all = await lookups.ValuesAsync(f.LookupKey, true, ct);
                var current = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
                choices = [.. all.Where(c => c.Active || current.Contains(c.Key))];
            }

            inputs.Add(new CustomFieldInput(f, value, referenceLabel, choices, errors?.GetValueOrDefault(f.Key)));
        }

        return new CustomFieldForm(recordType, inputs);
    }

    public async Task<IReadOnlyList<CustomFieldDisplay>> DisplayAsync(string recordType, string? json, CancellationToken ct = default)
    {
        var values = Parse(json);
        if (values.Count == 0)
        {
            return [];
        }

        var shown = new List<CustomFieldDisplay>();
        foreach (var f in await FieldsAsync(recordType, false, ct))
        {
            var node = values[f.Key];
            if (node is null)
            {
                continue;
            }

            string text;
            string? href = null;
            switch (f.Type)
            {
                case CustomFieldType.Bool:
                    text = node.GetValue<bool>() ? "Ja" : "Nein";
                    break;
                case CustomFieldType.Number:
                    text = node.GetValue<decimal>().ToString("#,##0.##########", CultureInfo.GetCultureInfo("de-DE"));
                    break;
                case CustomFieldType.Date:
                    text = DateOnly.TryParseExact(node.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                        ? d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : node.ToString();
                    break;
                case CustomFieldType.Select or CustomFieldType.MultiSelect when f.LookupKey is not null:
                    var all = await lookups.ValuesAsync(f.LookupKey, true, ct);
                    var keys = node is JsonArray array ? array.Select(a => a?.ToString() ?? "") : [node.ToString()];
                    text = string.Join(", ", keys.Select(k => all.FirstOrDefault(v => v.Key == k)?.Label ?? k));
                    break;
                case CustomFieldType.Reference when node is JsonObject reference:
                    text = reference["label"]?.ToString() ?? "";
                    href = long.TryParse(reference["id"]?.ToString(), out var id) ? links.Href(f.ReferenceType, id) : null;
                    break;
                default:
                    text = node.ToString();
                    break;
            }

            if (text.Length > 0)
            {
                shown.Add(new CustomFieldDisplay(f.Section, f.Label, text, href));
            }
        }

        return shown;
    }

    private static JsonObject Parse(string? json)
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
}
