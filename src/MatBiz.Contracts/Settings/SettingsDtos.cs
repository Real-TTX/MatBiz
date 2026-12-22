namespace MatBiz.Contracts.Settings;

/// <summary>The value of a setting on one level, as a form or the API sees it. A secret never carries its value, only <see cref="IsSet"/>.</summary>
/// <param name="Key">The key of the setting.</param>
/// <param name="Value">The value; null for a secret and for no value.</param>
/// <param name="IsSet">Whether there is a value (a secret: a stored one that can still be read).</param>
/// <param name="IsOwn">Whether the value is stored on this level (else it comes from the installation or the default).</param>
public sealed record SettingValueDto(string Key, string? Value, bool IsSet, bool IsOwn);

/// <summary>
/// The settings of a module on one level: what the form draws. On the level of a company <see cref="Definitions"/> holds only the settings of
/// <see cref="SettingScope.Company"/>, <see cref="Values"/> the company's own values and <see cref="Installation"/> what holds for every company
/// (shown as the placeholder); on the level of the installation every setting and its value (stored or default).
/// </summary>
/// <param name="ModuleId">The module (<c>kernel</c> for the kernel's own settings).</param>
/// <param name="Level">The level: <see cref="SettingScope.Company"/> or <see cref="SettingScope.Global"/>.</param>
/// <param name="Definitions">The settings of the level, in the order of the manifest.</param>
/// <param name="Values">A value per setting of <see cref="Definitions"/>.</param>
/// <param name="Installation">On the level of a company: the value of the installation per setting; else empty.</param>
/// <param name="Revision">The revision of the level: saved with it, a change in between is a conflict.</param>
public sealed record SettingsFormDto(
    string ModuleId,
    SettingScope Level,
    IReadOnlyList<SettingDefinition> Definitions,
    IReadOnlyList<SettingValueDto> Values,
    IReadOnlyList<SettingValueDto> Installation,
    long Revision);

/// <summary>
/// What a form or a client saves on one level. A key that is not in <see cref="Values"/> stays as it is; an empty value means "the value of the
/// installation" on the level of a company and "the default" on the level of the installation; an empty secret keeps what it had.
/// </summary>
/// <param name="Values">The values by key.</param>
/// <param name="Clear">The secrets to remove.</param>
/// <param name="Revision">The revision the caller saw (<see cref="SettingsFormDto.Revision"/>); null checks nothing.</param>
public sealed record SettingsInput(IReadOnlyDictionary<string, string?>? Values = null, IReadOnlyList<string>? Clear = null, long? Revision = null);

/// <summary>What is wrong with the value of a setting: a key of the text catalogue (<c>settings.Error.Min</c>) and the values of its placeholders.</summary>
/// <param name="TextKey">The key of the text.</param>
/// <param name="Args">The values of <c>{0}</c>, <c>{1}</c> of the text.</param>
public sealed record SettingErrorDto(string TextKey, IReadOnlyList<object> Args)
{
    /// <summary>An error without values.</summary>
    public SettingErrorDto(string textKey)
        : this(textKey, [])
    {
    }
}

/// <summary>The outcome of saving: the errors by key (nothing was saved), or none and the form as it is now.</summary>
/// <param name="Errors">The errors by key; empty when saved.</param>
/// <param name="Form">The settings after saving; null when there were errors.</param>
public sealed record SettingsSaveResult(IReadOnlyDictionary<string, SettingErrorDto> Errors, SettingsFormDto? Form)
{
    /// <summary>Whether the values were saved.</summary>
    public bool Saved => Errors.Count == 0;
}

/// <summary>A module with settings the one who acts may change (<c>GET /api/apps/v1/settings</c>).</summary>
/// <param name="Id">The module (<c>kernel</c> for the kernel).</param>
/// <param name="Name">Its name in the language of the reader.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Company">Whether the actor may change values of the company.</param>
/// <param name="Global">Whether the actor may change the values of the installation.</param>
public sealed record SettingsModuleDto(string Id, string Name, string Icon, bool Company, bool Global);

/// <summary>The fixed groups of the page "Settings" (<c>/Settings</c>).</summary>
public enum SettingsGroup
{
    /// <summary>The company: master data, general settings, number ranges.</summary>
    Company = 0,

    /// <summary>The settings of the modules.</summary>
    Modules = 1,

    /// <summary>Data: fields, value lists, events, webhooks, audit log.</summary>
    Data = 2,

    /// <summary>The installation: companies, accounts, security, connections (administrators only).</summary>
    Technical = 3,
}

/// <summary>An entry of the page "Settings": a page of the administration.</summary>
/// <param name="Key">A unique key (<c>general</c>, <c>module.sample</c>).</param>
/// <param name="TitleKey">The text key of its title.</param>
/// <param name="DescriptionKey">The text key of a line under it; null for none.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Href">The page.</param>
/// <param name="Group">The group it stands in.</param>
/// <param name="Order">Its place in the group.</param>
public sealed record SettingsEntryDto(string Key, string TitleKey, string? DescriptionKey, string Icon, string Href, SettingsGroup Group, int Order);

/// <summary>A group of the page "Settings" and its entries in order.</summary>
/// <param name="Group">The group.</param>
/// <param name="Entries">Its entries.</param>
public sealed record SettingsGroupDto(SettingsGroup Group, IReadOnlyList<SettingsEntryDto> Entries);
