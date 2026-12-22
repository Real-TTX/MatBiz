using System.Globalization;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Settings;

namespace MatBiz.Kernel.Settings;

/// <summary>
/// The checks of setting values against their definitions, as pure functions (port of <c>Validate</c>, <c>Normalize</c>, <c>CheckNumber</c> and
/// <c>CheckLength</c> of generation 2). A required field is required only while it is shown; on the level of a company an empty value means
/// "the value of the installation"; an empty secret keeps what it had. An error is a text key with its values, never a sentence.
/// </summary>
public static class SettingRules
{
    /// <summary>The value is missing.</summary>
    public const string Required = "settings.Error.Required";

    /// <summary>Not yes or no.</summary>
    public const string NotBool = "settings.Error.Bool";

    /// <summary>Not one of the options.</summary>
    public const string NotOption = "settings.Error.Option";

    /// <summary>Not an address with http or https.</summary>
    public const string NotUrl = "settings.Error.Url";

    /// <summary>Not an e-mail address.</summary>
    public const string NotEmail = "settings.Error.Email";

    /// <summary>Not a number.</summary>
    public const string NotNumber = "settings.Error.Number";

    /// <summary>A number below the smallest value: <c>{0}</c> is it.</summary>
    public const string Min = "settings.Error.Min";

    /// <summary>A number above the largest value: <c>{0}</c> is it.</summary>
    public const string Max = "settings.Error.Max";

    /// <summary>A text shorter than its shortest length: <c>{0}</c> is it.</summary>
    public const string MinLength = "settings.Error.MinLength";

    /// <summary>A text longer than its longest length: <c>{0}</c> is it.</summary>
    public const string MaxLength = "settings.Error.MaxLength";

    /// <summary>The value does not match the pattern.</summary>
    public const string Pattern = "settings.Error.Pattern";

    /// <summary>A key that is no setting of the level.</summary>
    public const string Unknown = "settings.Error.Unknown";

    /// <summary>
    /// The errors of <paramref name="posted"/> by key; empty when every value is fine. A field hidden by its condition (<see cref="SettingDefinition.ShowIf"/>)
    /// is not required, nor one with a default (empty means the default); on the level of a company (<paramref name="companyLevel"/>) nothing is required, an empty value means the installation's.
    /// </summary>
    /// <param name="definitions">The settings of the level.</param>
    /// <param name="posted">The values by key, as a form or a client sent them.</param>
    /// <param name="companyLevel">The level of a company.</param>
    public static IReadOnlyDictionary<string, SettingErrorDto> Validate(
        IReadOnlyList<SettingDefinition> definitions,
        IReadOnlyDictionary<string, string?> posted,
        bool companyLevel)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(posted);
        var errors = new Dictionary<string, SettingErrorDto>(StringComparer.Ordinal);
        foreach (var d in definitions)
        {
            posted.TryGetValue(d.Key, out var raw);
            var value = Normalize(d, raw);
            if (string.IsNullOrEmpty(value))
            {
                // on the level of a company an empty value means "the value of the installation", with a default it means the default; an empty
                // secret keeps what it had
                if (d.Required && string.IsNullOrEmpty(d.Default) && !companyLevel && d.Type != SettingType.Secret && IsVisible(d, definitions, posted))
                {
                    errors[d.Key] = new SettingErrorDto(Required);
                }

                continue;
            }

            var problem = d.Type switch
            {
                SettingType.Number => CheckNumber(d, value),
                SettingType.Bool => value is "true" or "false" ? null : new SettingErrorDto(NotBool),
                SettingType.Select => d.Options.Any(o => o.Value == value) ? null : new SettingErrorDto(NotOption),
                SettingType.Url => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? CheckLength(d, value) : new SettingErrorDto(NotUrl),
                SettingType.Email => IsEmail(value) ? CheckLength(d, value) : new SettingErrorDto(NotEmail),
                _ => CheckLength(d, value),
            };
            if (problem is null && d.Pattern is not null && !Regex.IsMatch(value, d.Pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)))
            {
                problem = new SettingErrorDto(Pattern);
            }

            if (problem is not null)
            {
                errors[d.Key] = problem;
            }
        }

        return errors;
    }

    /// <summary>
    /// A value as it is stored: trimmed (not a text area or a secret), empty as null; a switch posts <c>true,false</c> or <c>false</c> (its
    /// hidden field), a plain checkbox <c>on</c>: that is <c>true</c> or <c>false</c>.
    /// </summary>
    public static string? Normalize(SettingDefinition definition, string? value)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var trimmed = definition.Type is SettingType.Textarea or SettingType.Secret ? value : value?.Trim();
        if (definition.Type == SettingType.Bool && !string.IsNullOrEmpty(trimmed))
        {
            var parts = trimmed.Split(',', StringSplitOptions.TrimEntries);
            return parts.Any(v => v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "on") ? "true"
                : parts.All(v => v.Equals("false", StringComparison.OrdinalIgnoreCase)) ? "false"
                : trimmed;
        }

        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// Whether <paramref name="definition"/> is shown with <paramref name="values"/>: always without a condition, and when the setting it depends
    /// on is not on this level (its value comes from elsewhere); else when that one has <see cref="SettingDefinition.ShowValue"/>.
    /// </summary>
    public static bool IsVisible(SettingDefinition definition, IReadOnlyList<SettingDefinition> definitions, IReadOnlyDictionary<string, string?> values)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(values);
        if (definition.ShowIf is null || definitions.FirstOrDefault(x => x.Key == definition.ShowIf) is not { } controller)
        {
            return true;
        }

        var value = Normalize(controller, values.GetValueOrDefault(definition.ShowIf)) ?? string.Empty;
        return definition.ShowValue.Split(',', StringSplitOptions.TrimEntries).Contains(value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A number of a setting (<see cref="SettingType.Number"/>), read without a culture.</summary>
    public static bool TryNumber(string? value, out decimal number) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out number);

    private static SettingErrorDto? CheckNumber(SettingDefinition d, string value)
    {
        if (!TryNumber(value, out var number))
        {
            return new SettingErrorDto(NotNumber);
        }

        if (d.Min is { } min && number < min)
        {
            return new SettingErrorDto(Min, [min]);
        }

        return d.Max is { } max && number > max ? new SettingErrorDto(Max, [max]) : null;
    }

    private static SettingErrorDto? CheckLength(SettingDefinition d, string value)
    {
        if (d.Min is { } min && value.Length < min)
        {
            return new SettingErrorDto(MinLength, [(int)min]);
        }

        return d.Max is { } max && value.Length > max ? new SettingErrorDto(MaxLength, [(int)max]) : null;
    }

    private static bool IsEmail(string value)
    {
        var at = value.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at < value.Length - 1 && at == value.LastIndexOf('@') && !value.Any(char.IsWhiteSpace);
    }
}
