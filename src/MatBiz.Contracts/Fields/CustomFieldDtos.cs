using System.Text.Json.Serialization;

namespace MatBiz.Contracts.Fields;

/// <summary>The kind of a custom field; fixed once the field exists (the values in the records depend on it). In JSON as its name (<c>Select</c>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CustomFieldType>))]
public enum CustomFieldType
{
    /// <summary>One line of text (at most 500 characters), stored as a string.</summary>
    Text,

    /// <summary>Several lines (at most 4000 characters), stored as a string.</summary>
    LongText,

    /// <summary>A number, stored as a JSON number.</summary>
    Number,

    /// <summary>A day, stored as <c>yyyy-MM-dd</c>.</summary>
    Date,

    /// <summary>Yes or no, stored as a boolean.</summary>
    Bool,

    /// <summary>One value of a value list, stored as its key.</summary>
    Select,

    /// <summary>Several values of a value list, stored as an array of keys.</summary>
    MultiSelect,

    /// <summary>A record of another kind, stored as <c>{"id": "&lt;AppId&gt;", "label": "…"}</c>.</summary>
    Reference,
}

/// <summary>A kind of record that carries custom fields (<c>contacts.contact</c>), as a module declared it.</summary>
/// <param name="Type">The kind of record.</param>
/// <param name="Label">Its name in the language of the one who reads.</param>
/// <param name="ModuleId">The module.</param>
public sealed record CustomFieldTargetDto(string Type, string Label, string ModuleId);

/// <summary>A custom field of a kind of record in the company.</summary>
/// <param name="Id">The id of the definition (its <c>AppId</c>).</param>
/// <param name="RecordType">The kind of record (<c>contacts.contact</c>).</param>
/// <param name="Key">The key: the name of the value in <c>customFields</c> of the API and of events; fixed.</param>
/// <param name="Label">The label.</param>
/// <param name="Type">The kind; fixed.</param>
/// <param name="Section">The section of the form it stands in; null for "more".</param>
/// <param name="SortOrder">The place in its section: lower first.</param>
/// <param name="Required">Whether a value is required.</param>
/// <param name="LookupKey">The value list of a choice.</param>
/// <param name="ReferenceType">The kind of record a reference points to.</param>
/// <param name="Hint">A hint under the field.</param>
/// <param name="Active">Whether it is in the forms; a field that is switched off keeps its values.</param>
/// <param name="Revision">The revision of the definition.</param>
public sealed record CustomFieldDto(
    Guid Id,
    string RecordType,
    string Key,
    string Label,
    CustomFieldType Type,
    string? Section,
    int SortOrder,
    bool Required,
    string? LookupKey,
    string? ReferenceType,
    string? Hint,
    bool Active,
    long Revision);

/// <summary>A new custom field, or a change of one (the key and the kind stay as they were).</summary>
public sealed record CustomFieldInput
{
    /// <summary>The field to change; null for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The kind of record.</summary>
    public string RecordType { get; init; } = string.Empty;

    /// <summary>The key of a new field; null takes it from the label. Ignored for a change.</summary>
    public string? Key { get; init; }

    /// <summary>The label.</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>The kind; a change to another kind is refused (<c>type_fixed</c>).</summary>
    public CustomFieldType Type { get; init; }

    public string? Section { get; init; }

    public int SortOrder { get; init; }

    public bool Required { get; init; }

    /// <summary>The value list of a choice (<see cref="CustomFieldType.Select"/>, <see cref="CustomFieldType.MultiSelect"/>).</summary>
    public string? LookupKey { get; init; }

    /// <summary>The kind of record of a <see cref="CustomFieldType.Reference"/>.</summary>
    public string? ReferenceType { get; init; }

    public string? Hint { get; init; }

    public bool Active { get; init; } = true;
}

/// <summary>What a rule said about the value of one field: the key of the text in the catalogue and the values of its placeholders.</summary>
/// <param name="TextKey">The key of the text (<c>fields.Error.Required</c>).</param>
/// <param name="Args">The values of <c>{0}</c>, <c>{1}</c>.</param>
public sealed record CustomFieldError(string TextKey, IReadOnlyList<string> Args);

/// <summary>The checked values: the JSON to store (null when no value is left) or the errors by the key of the field.</summary>
/// <param name="Json">The JSON object of the values, for the module's <c>CustomValues</c>.</param>
/// <param name="Errors">The errors by key; empty when all is well.</param>
public sealed record CustomFieldResult(string? Json, IReadOnlyDictionary<string, CustomFieldError> Errors)
{
    /// <summary>No field has an error.</summary>
    public bool Succeeded => Errors.Count == 0;
}

/// <summary>A field of a form with its current text, its choices and what was wrong with it.</summary>
/// <param name="Field">The definition.</param>
/// <param name="Value">The value as the form field shows it (several choices joined by a comma; a reference: its id).</param>
/// <param name="ReferenceLabel">The label of a reference.</param>
/// <param name="Choices">The values of a choice: the active ones and those the record has.</param>
/// <param name="Error">The error, in the language of the one who acts; null when there is none.</param>
public sealed record CustomFieldFormFieldDto(CustomFieldDto Field, string Value, string? ReferenceLabel, IReadOnlyList<LookupValueDto> Choices, string? Error);

/// <summary>The custom fields of a form (the model of the partial <c>_CustomFields</c>).</summary>
/// <param name="RecordType">The kind of record.</param>
/// <param name="Fields">The fields, in their sections and order.</param>
public sealed record CustomFieldFormDto(string RecordType, IReadOnlyList<CustomFieldFormFieldDto> Fields)
{
    /// <summary>The kind has no active field.</summary>
    public bool IsEmpty => Fields.Count == 0;
}

/// <summary>A value of a record as it is shown.</summary>
/// <param name="Section">The section; null for "more".</param>
/// <param name="Label">The label of the field.</param>
/// <param name="Text">The value as text in the language of the one who reads.</param>
/// <param name="Href">The page of a referenced record; null when there is none (or its module is off).</param>
public sealed record CustomFieldDisplayDto(string? Section, string Label, string Text, string? Href);

/// <summary>A choice of a filter.</summary>
/// <param name="Value">What the filter sends (<c>logistik</c>, <c>true</c>).</param>
/// <param name="Label">What it shows.</param>
public sealed record CustomFieldFilterOptionDto(string Value, string Label);

/// <summary>A filter of a list from a custom field: every choice and every yes/no field.</summary>
/// <param name="Name">The name of the filter in the address (<c>cf-industry</c>).</param>
/// <param name="Key">The key of the field.</param>
/// <param name="Label">The label.</param>
/// <param name="Type">The kind of the field.</param>
/// <param name="Options">The choices.</param>
public sealed record CustomFieldFilterDto(string Name, string Key, string Label, CustomFieldType Type, IReadOnlyList<CustomFieldFilterOptionDto> Options)
{
    /// <summary>The prefix of the name of a filter of a custom field.</summary>
    public const string Prefix = "cf-";
}
