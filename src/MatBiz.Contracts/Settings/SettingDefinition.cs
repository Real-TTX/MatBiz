namespace MatBiz.Contracts.Settings;

/// <summary>The kind of value of a setting (and the field the form draws for it).</summary>
public enum SettingType
{
    /// <summary>A line of text.</summary>
    Text = 0,

    /// <summary>Several lines of text.</summary>
    Textarea = 1,

    /// <summary>A number.</summary>
    Number = 2,

    /// <summary>Yes or no.</summary>
    Bool = 3,

    /// <summary>One of <see cref="SettingDefinition.Options"/>.</summary>
    Select = 4,

    /// <summary>An address on the web.</summary>
    Url = 5,

    /// <summary>An e-mail address.</summary>
    Email = 6,

    /// <summary>Kept encrypted and never sent back (the form says "set" or "not set").</summary>
    Secret = 7,
}

/// <summary>Where the value of a setting lives.</summary>
public enum SettingScope
{
    /// <summary>One value for the installation; only administrators change it.</summary>
    Global = 0,

    /// <summary>A value of the installation that each company can override.</summary>
    Company = 1,
}

/// <summary>A choice of a <see cref="SettingType.Select"/> setting.</summary>
/// <param name="Value">The stored value.</param>
/// <param name="LabelKey">The text key of its label.</param>
public sealed record SettingOption(string Value, string LabelKey);

/// <summary>
/// A setting a module declares in its manifest (<c>Setting(…)</c>). The type is laid out by K-05; storing it, checking values and drawing the
/// form come with K-09. Labels and hints are keys of the text catalogue.
/// </summary>
/// <param name="Key">The key, with the prefix of the module (<c>items.priceMode</c>).</param>
/// <param name="LabelKey">The text key of its label.</param>
/// <param name="Type">The kind of value.</param>
public sealed record SettingDefinition(string Key, string LabelKey, SettingType Type)
{
    /// <summary>The text key of a hint; null for none.</summary>
    public string? HintKey { get; init; }

    /// <summary>The value when nobody set one.</summary>
    public string? Default { get; init; }

    /// <summary>Whether a value is needed (only while the field is shown).</summary>
    public bool Required { get; init; }

    /// <summary>The choices of a <see cref="SettingType.Select"/>.</summary>
    public IReadOnlyList<SettingOption> Options { get; init; } = [];

    /// <summary>The key of a bool or select setting this one depends on: shown (and required) only when that one has <see cref="ShowValue"/>.</summary>
    public string? ShowIf { get; init; }

    /// <summary>The value of <see cref="ShowIf"/> that shows this setting.</summary>
    public string ShowValue { get; init; } = "true";

    /// <summary>A number: the smallest value; a text: the shortest length.</summary>
    public decimal? Min { get; init; }

    /// <summary>A number: the largest value; a text: the longest length.</summary>
    public decimal? Max { get; init; }

    /// <summary>A regular expression the value has to match.</summary>
    public string? Pattern { get; init; }

    /// <summary>The text key of the heading the form groups it under.</summary>
    public string? Group { get; init; }

    /// <summary>Where the value lives.</summary>
    public SettingScope Scope { get; init; } = SettingScope.Company;

    /// <summary>
    /// What MatBiz remembers by itself (when a connection was checked last, C-04), no choice of a person: no form and no client shows it, no save
    /// takes it and it does not count for the revision of its level. The code that owns it writes it; reading goes the usual way.
    /// </summary>
    public bool IsState { get; init; }

    /// <summary>The module that declared it (set by the manifest).</summary>
    public string ModuleId { get; init; } = string.Empty;
}
