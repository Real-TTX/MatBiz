using System.Globalization;
using System.Text.Json.Nodes;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Fields;

/// <summary>
/// The custom fields of the actor's company for a module. The module keeps the values as JSON in the column <c>CustomValues</c> of its record
/// (<see cref="IHasCustomValues"/>): text and dates as strings (<c>yyyy-MM-dd</c>), numbers as numbers, yes/no as booleans, a choice as the
/// key of the value, several choices as an array of keys, a reference as <c>{"id": "&lt;AppId&gt;", "label": "…"}</c>. It gives them out as
/// <c>customFields</c> in its DTOs and events (<see cref="CustomFieldJson.Element"/>) and takes them in the API in the same shape
/// (<see cref="CustomFieldJson.Read"/>). Fields that are switched off keep their values.
/// </summary>
public interface ICustomFields
{
    /// <summary>The fields of <paramref name="recordType"/> (only the active ones unless <paramref name="includeInactive"/>), in their sections and order.</summary>
    Task<IReadOnlyList<CustomFieldDto>> FieldsAsync(string recordType, bool includeInactive = false, CancellationToken ct = default);

    /// <summary>Checks posted values (key → texts) against the fields and merges them into <paramref name="previousJson"/> (<see cref="CustomFieldRules"/>).</summary>
    Task<CustomFieldResult> ValidateAsync(string recordType, IReadOnlyDictionary<string, string[]> input, string? previousJson, CancellationToken ct = default);

    /// <summary>The fields of a form with their values: from the record, or what was posted when the form comes back with <paramref name="errors"/>.</summary>
    Task<CustomFieldFormDto> FormAsync(
        string recordType,
        string? json,
        IReadOnlyDictionary<string, string[]>? posted = null,
        IReadOnlyDictionary<string, CustomFieldError>? errors = null,
        CancellationToken ct = default);

    /// <summary>The values of a record as they are shown, in the language of the one who acts (only fields with a value).</summary>
    Task<IReadOnlyList<CustomFieldDisplayDto>> DisplayAsync(string recordType, string? json, CancellationToken ct = default);

    /// <summary>A filter for every active choice and yes/no field of <paramref name="recordType"/>; applied with <see cref="CustomFieldQuery.Apply{T}(IQueryable{T}, System.Linq.Expressions.Expression{Func{T, string}}, CustomFieldFilterDto, string)"/>.</summary>
    Task<IReadOnlyList<CustomFieldFilterDto>> FiltersAsync(string recordType, CancellationToken ct = default);
}

/// <summary><see cref="ICustomFields"/> over the kernel's definitions and value lists.</summary>
internal sealed class CustomFields(IBizHost host, KernelDbContext db, ILookups lookups, IRecordLinks links) : ICustomFields
{
    public async Task<IReadOnlyList<CustomFieldDto>> FieldsAsync(string recordType, bool includeInactive = false, CancellationToken ct = default) =>
        host.Actor.CompanyId is null || string.IsNullOrEmpty(recordType) ? [] : await CustomFieldService.FieldsAsync(db, recordType, includeInactive, ct);

    public async Task<CustomFieldResult> ValidateAsync(string recordType, IReadOnlyDictionary<string, string[]> input, string? previousJson, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var fields = await FieldsAsync(recordType, false, ct);
        var lists = new Dictionary<string, IReadOnlyList<LookupValueDto>>(StringComparer.Ordinal);
        foreach (var key in fields.Where(f => f.Type is CustomFieldType.Select or CustomFieldType.MultiSelect && input.ContainsKey(f.Key))
                     .Select(f => f.LookupKey).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            lists[key] = await lookups.ValuesAsync(key, true, ct);
        }

        return await LabelReferencesAsync(fields, CustomFieldRules.Validate(fields, input, previousJson, lists), ct);
    }

    public async Task<CustomFieldFormDto> FormAsync(
        string recordType,
        string? json,
        IReadOnlyDictionary<string, string[]>? posted = null,
        IReadOnlyDictionary<string, CustomFieldError>? errors = null,
        CancellationToken ct = default)
    {
        var fields = await FieldsAsync(recordType, false, ct);
        var values = CustomFieldRules.Parse(json);
        var language = host.Actor.Language;
        var inputs = new List<CustomFieldFormFieldDto>();
        foreach (var f in fields)
        {
            string value;
            string? referenceLabel;
            if (posted is not null && posted.TryGetValue(f.Key, out var sent))
            {
                var texts = sent.Where(s => !string.IsNullOrEmpty(s));
                value = f.Type == CustomFieldType.Bool ? texts.FirstOrDefault() ?? "false" : string.Join(",", texts);
                referenceLabel = posted.TryGetValue(f.Key + CustomFieldJson.LabelSuffix, out var l) ? l.FirstOrDefault() : null;
            }
            else
            {
                var node = values[f.Key];
                value = node switch
                {
                    null => string.Empty,
                    JsonArray array => string.Join(",", array.Select(a => a?.ToString())),
                    JsonObject reference => reference["id"]?.ToString() ?? string.Empty,
                    JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
                    JsonValue v when v.TryGetValue<decimal>(out var d) => d.ToString("0.############", CultureInfo.InvariantCulture),
                    _ => node.ToString(),
                };
                referenceLabel = (node as JsonObject)?["label"]?.ToString();
            }

            IReadOnlyList<LookupValueDto> choices = [];
            if (f.LookupKey is not null && f.Type is CustomFieldType.Select or CustomFieldType.MultiSelect)
            {
                var current = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
                choices = [.. (await lookups.ValuesAsync(f.LookupKey, true, ct)).Where(c => c.Active || current.Contains(c.Key))];
            }

            var error = errors?.GetValueOrDefault(f.Key) is { } e ? Text.In(language, e.TextKey, [.. e.Args]) : null;
            inputs.Add(new CustomFieldFormFieldDto(f, value, referenceLabel, choices, error));
        }

        return new CustomFieldFormDto(recordType, inputs);
    }

    public async Task<IReadOnlyList<CustomFieldDisplayDto>> DisplayAsync(string recordType, string? json, CancellationToken ct = default)
    {
        var values = CustomFieldRules.Parse(json);
        if (values.Count == 0)
        {
            return [];
        }

        var language = host.Actor.Language;
        var culture = CultureInfo.GetCultureInfo(BizLanguages.Normalize(language));
        var shown = new List<CustomFieldDisplayDto>();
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
                case CustomFieldType.Bool when node is JsonValue v && v.TryGetValue<bool>(out var yes):
                    text = Text.In(language, yes ? "fields.Yes" : "fields.No");
                    break;
                case CustomFieldType.Number when node is JsonValue v && v.TryGetValue<decimal>(out var number):
                    text = number.ToString("#,##0.##########", culture);
                    break;
                case CustomFieldType.Date:
                    text = CustomFieldRules.TryDate(node.ToString(), out var date) ? date.ToString("d", culture) : node.ToString();
                    break;
                case CustomFieldType.Select or CustomFieldType.MultiSelect when f.LookupKey is not null:
                    var all = await lookups.ValuesAsync(f.LookupKey, true, ct);
                    var keys = node is JsonArray array ? array.Select(a => a?.ToString() ?? string.Empty) : [node.ToString()];
                    text = string.Join(", ", keys.Select(k => all.FirstOrDefault(c => c.Key == k)?.Label ?? k));
                    break;
                case CustomFieldType.Reference when node is JsonObject reference:
                    text = reference["label"]?.ToString() ?? string.Empty;
                    if (CustomFieldRules.ReferenceId(reference) is { } id)
                    {
                        href = Href(f.ReferenceType, id);
                        text = text.Length == 0 ? id.ToString("D") : text;
                    }

                    break;
                default:
                    text = node.ToString();
                    break;
            }

            if (text.Length > 0)
            {
                shown.Add(new CustomFieldDisplayDto(f.Section, f.Label, text, href));
            }
        }

        return shown;
    }

    public async Task<IReadOnlyList<CustomFieldFilterDto>> FiltersAsync(string recordType, CancellationToken ct = default)
    {
        var language = host.Actor.Language;
        var filters = new List<CustomFieldFilterDto>();
        foreach (var field in await FieldsAsync(recordType, false, ct))
        {
            IReadOnlyList<CustomFieldFilterOptionDto> options;
            switch (field.Type)
            {
                case CustomFieldType.Bool:
                    options = [new("true", Text.In(language, "fields.Yes")), new("false", Text.In(language, "fields.No"))];
                    break;
                case CustomFieldType.Select or CustomFieldType.MultiSelect when field.LookupKey is not null:
                    options = [.. (await lookups.ValuesAsync(field.LookupKey, false, ct)).Select(v => new CustomFieldFilterOptionDto(v.Key, v.Label))];
                    break;
                default:
                    continue;
            }

            if (options.Count > 0)
            {
                filters.Add(new CustomFieldFilterDto(CustomFieldFilterDto.Prefix + field.Key, field.Key, field.Label, field.Type, options));
            }
        }

        return filters;
    }

    /// <summary>The page of a referenced record (<see cref="IRecordLinks"/>); null when the module of its kind is off (the label stays).</summary>
    private string? Href(string? recordType, Guid id) => recordType is null ? null : links.HrefOf(new RecordRef(recordType, id));

    /// <summary>
    /// A reference that came without a label (a picker posts only the id) gets the title of its record from the source of its kind (K-13); one
    /// that cannot be found keeps its empty label, and a source that fails does not stop the save.
    /// </summary>
    private async Task<CustomFieldResult> LabelReferencesAsync(IReadOnlyList<CustomFieldDto> fields, CustomFieldResult result, CancellationToken ct)
    {
        if (!result.Succeeded || result.Json is null)
        {
            return result;
        }

        var values = CustomFieldRules.Parse(result.Json);
        var changed = false;
        foreach (var f in fields.Where(f => f.Type == CustomFieldType.Reference && f.ReferenceType is not null))
        {
            if (values[f.Key] is not JsonObject reference
                || !string.IsNullOrEmpty(reference["label"]?.ToString())
                || CustomFieldRules.ReferenceId(reference) is not { } id)
            {
                continue;
            }

            RecordSummaryDto? found;
            try
            {
                found = await links.FindAsync(new RecordRef(f.ReferenceType!, id), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                found = null;
            }

            if (found is { Title.Length: > 0 } record)
            {
                reference["label"] = record.Title.Length > CustomFieldRules.MaxReferenceLabel ? record.Title[..CustomFieldRules.MaxReferenceLabel] : record.Title;
                changed = true;
            }
        }

        return changed ? result with { Json = values.ToJsonString() } : result;
    }
}
