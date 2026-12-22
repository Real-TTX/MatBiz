using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Texts;
using MatUi.Razor;

namespace MatBiz.Web.Settings;

/// <summary>
/// What the partial <c>_SettingsForm</c> draws for the settings of one module on one level: the form of the service, the values the actor just
/// posted (shown again after an error), the tabs of the levels and where they lead. The names of the fields are <see cref="FieldPrefix"/> and
/// the key (<c>s_sample.notify</c>), the switch that removes a secret <see cref="ClearPrefix"/> and the key.
/// </summary>
public sealed class SettingsFormView
{
    /// <summary>The prefix of the field of a setting.</summary>
    public const string FieldPrefix = "s_";

    /// <summary>The prefix of the switch that removes a secret.</summary>
    public const string ClearPrefix = "c_";

    /// <param name="form">The settings of the level.</param>
    /// <param name="url">The page of the form without the level (<c>/Settings/Module?id=sample</c>).</param>
    /// <param name="levels">The levels the actor may change, for the tabs.</param>
    /// <param name="posted">The values the actor posted (after an error); null for none.</param>
    public SettingsFormView(SettingsFormDto form, string url, IReadOnlyList<SettingScope> levels, IReadOnlyDictionary<string, string?>? posted = null)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(levels);
        Form = form;
        Url = url;
        Levels = levels;
        Posted = posted;
    }

    /// <summary>The settings of the level.</summary>
    public SettingsFormDto Form { get; }

    /// <summary>The page of the form without the level.</summary>
    public string Url { get; }

    /// <summary>The levels the actor may change: two give the tabs "This company" and "All companies".</summary>
    public IReadOnlyList<SettingScope> Levels { get; }

    /// <summary>The values posted before (after an error); null for none.</summary>
    public IReadOnlyDictionary<string, string?>? Posted { get; }

    /// <summary>The level of a company.</summary>
    public bool IsCompanyLevel => Form.Level == SettingScope.Company;

    /// <summary>The settings in their groups (the text key of the group; <c>settings.Group.General</c> for those without one), in order.</summary>
    public IEnumerable<IGrouping<string, SettingDefinition>> Groups => Form.Definitions.GroupBy(d => d.Group ?? "settings.Group.General");

    /// <summary>The page of <paramref name="level"/>.</summary>
    public string UrlOf(SettingScope level) => Url + (Url.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "level=" + LevelName(level);

    /// <summary>The name of a level in an address: <c>company</c> or <c>global</c>.</summary>
    public static string LevelName(SettingScope level) => level == SettingScope.Global ? "global" : "company";

    /// <summary>The value of the level (or the one posted).</summary>
    public SettingValueDto ValueOf(SettingDefinition d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return Form.Values.FirstOrDefault(v => v.Key == d.Key) ?? new SettingValueDto(d.Key, null, false, false);
    }

    /// <summary>The value the field shows: the posted one after an error, else the stored one (never a secret).</summary>
    public string? FieldValue(SettingDefinition d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.Type == SettingType.Secret)
        {
            return null;
        }

        return Posted is not null && Posted.TryGetValue(d.Key, out var posted) ? posted : ValueOf(d).Value;
    }

    /// <summary>The value of the installation (on the level of a company).</summary>
    public SettingValueDto? InstallationOf(SettingDefinition d) => Form.Installation.FirstOrDefault(v => v.Key == d?.Key);

    /// <summary>The value of the installation in words, for the placeholder and the empty choice: "Ja", the label of an option, "gesetzt" …</summary>
    public string InstallationText(SettingDefinition d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var value = InstallationOf(d);
        if (d.Type == SettingType.Secret)
        {
            return Text.T(value?.IsSet == true ? "settings.Form.Set" : "settings.Form.NotSet");
        }

        return Display(d, value?.Value);
    }

    /// <summary>A value in words: yes or no, the label of an option, the value itself, or "empty".</summary>
    public static string Display(SettingDefinition d, string? value)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (string.IsNullOrEmpty(value))
        {
            return Text.T("settings.Form.Empty");
        }

        return d.Type switch
        {
            _ when IsTimeZone(d) => PlaceChoices.TimeZoneName(value),
            SettingType.Bool => Text.T(value == "true" ? "settings.Form.Yes" : "settings.Form.No"),
            SettingType.Select => d.Options.FirstOrDefault(o => o.Value == value) is { } option ? Text.T(option.LabelKey) : value,
            _ => value,
        };
    }

    /// <summary>The choices of a select (and of a yes/no on the level of a company): first "as all companies" or "none" where empty is allowed.</summary>
    public IReadOnlyList<Choice> Choices(SettingDefinition d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var choices = new List<Choice>();
        if (IsCompanyLevel)
        {
            choices.Add(new Choice(string.Empty, Text.T("settings.Form.AsAll", InstallationText(d))));
        }
        else if (d.Type == SettingType.Select && !d.Required && d.Default is null)
        {
            choices.Add(new Choice(string.Empty, Text.T("settings.Form.None")));
        }

        if (d.Type == SettingType.Bool)
        {
            choices.Add(new Choice("true", Text.T("settings.Form.Yes")));
            choices.Add(new Choice("false", Text.T("settings.Form.No")));
        }
        else if (IsTimeZone(d))
        {
            choices.AddRange(PlaceChoices.TimeZones(FieldValue(d)));
        }
        else
        {
            choices.AddRange(d.Options.Select(o => new Choice(o.Value, Text.T(o.LabelKey))));
        }

        return choices;
    }

    /// <summary>The field another one depends on (<c>show-if</c>); null when it depends on none on this level.</summary>
    public string? ShowIf(SettingDefinition d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return d.ShowIf is { } key && Form.Definitions.Any(x => x.Key == key) ? FieldPrefix + key : null;
    }

    /// <summary>
    /// The values of that field that show this one (<c>show-value</c>): on the level of a company also the empty choice ("as all companies") when
    /// the installation's value shows it.
    /// </summary>
    public string? ShowValue(SettingDefinition d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (ShowIf(d) is null)
        {
            return null;
        }

        var controller = Form.Definitions.First(x => x.Key == d.ShowIf);
        var shows = d.ShowValue.Split(',', StringSplitOptions.TrimEntries);
        return IsCompanyLevel && shows.Contains(InstallationOf(controller)?.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            ? d.ShowValue + ","
            : d.ShowValue;
    }

    /// <summary>The hint under a field: the definition's, on the level of a company with the installation's value; a secret says whether it is set.</summary>
    public string? Hint(SettingDefinition d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var parts = new List<string>();
        if (d.HintKey is { } key)
        {
            parts.Add(Text.T(key));
        }

        if (d.Type == SettingType.Secret)
        {
            parts.Add(Text.T(ValueOf(d).IsSet ? "settings.Form.SecretSet" : "settings.Form.SecretNotSet"));
        }

        if (IsCompanyLevel && d.Type is not (SettingType.Bool or SettingType.Select) && !IsTimeZone(d))
        {
            parts.Add(Text.T("settings.Form.Installation", InstallationText(d)));
        }

        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    /// <summary>The placeholder of a field on the level of a company: the value of the installation; none on the installation's level.</summary>
    public string? Placeholder(SettingDefinition d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (!IsCompanyLevel || d.Type == SettingType.Secret)
        {
            return null;
        }

        return InstallationOf(d)?.Value is { Length: > 0 } value ? value : null;
    }

    /// <summary>The kind of the MatUi field of a setting.</summary>
    public string Kind(SettingDefinition d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return d.Type switch
        {
            _ when IsTimeZone(d) => "picker",
            SettingType.Bool => IsCompanyLevel ? "select" : "switch",
            SettingType.Select => "select",
            SettingType.Textarea => "textarea",
            SettingType.Number => "number",
            SettingType.Url => "url",
            SettingType.Email => "email",
            SettingType.Secret => "password",
            _ => "text",
        };
    }

    /// <summary>The kernel's time zone is stored as text and picked by name (<see cref="PlaceChoices.TimeZones"/>).</summary>
    private static bool IsTimeZone(SettingDefinition d) => d is { Key: KernelSettings.TimeZone, LabelKey: "settings.Kernel.TimeZone" };

    /// <summary>A bound of a number field as the browser reads it.</summary>
    public static string? Bound(SettingDefinition d, decimal? bound) =>
        d is { Type: SettingType.Number } && bound is { } b ? b.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>The longest length of a text field.</summary>
    public static int? MaxLength(SettingDefinition d) =>
        d is { Type: not (SettingType.Number or SettingType.Bool or SettingType.Select) } && d.Max is { } max ? (int)max : null;
}
