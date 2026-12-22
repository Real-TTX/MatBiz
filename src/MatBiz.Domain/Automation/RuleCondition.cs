using System.Globalization;
using System.Text.Json.Serialization;

namespace MatBiz.Domain.Automation;

/// <summary>How a condition compares a field of the event with its value.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ConditionOperator>))]
public enum ConditionOperator
{
    /// <summary>The field is the value (numbers as numbers, yes/no as yes/no, text without regard to case).</summary>
    Equals = 0,

    /// <summary>The field is not the value (a missing field too).</summary>
    NotEquals = 1,

    /// <summary>The text of the field contains the value (without regard to case).</summary>
    Contains = 2,

    /// <summary>The field is greater than the value (numbers as numbers, else text without regard to case).</summary>
    GreaterThan = 3,

    /// <summary>The field is less than the value.</summary>
    LessThan = 4,

    /// <summary>The event has no such field, or its text is empty.</summary>
    IsEmpty = 5,

    /// <summary>The event has the field with a text that is not empty.</summary>
    IsNotEmpty = 6,
}

/// <summary>
/// One condition of a rule: a field of the event (<see cref="RuleFields"/>), a comparison and a value. A rule runs only when all of its
/// conditions hold (<see cref="All"/>). Data only: no expression, no script.
/// </summary>
/// <param name="Field">The name of the field (<c>name</c>, <c>total</c>); case does not matter.</param>
/// <param name="Operator">The comparison.</param>
/// <param name="Value">The value to compare with (none for <see cref="ConditionOperator.IsEmpty"/> and <see cref="ConditionOperator.IsNotEmpty"/>).</param>
public sealed record RuleCondition(string Field, ConditionOperator Operator, string? Value)
{
    /// <summary>Whether every condition of <paramref name="conditions"/> holds for <paramref name="fields"/>; no condition always holds.</summary>
    public static bool All(IEnumerable<RuleCondition> conditions, RuleFields fields)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        return conditions.All(c => c.Matches(fields));
    }

    /// <summary>Whether a comparison needs a value.</summary>
    public static bool NeedsValue(ConditionOperator op) => op is not (ConditionOperator.IsEmpty or ConditionOperator.IsNotEmpty);

    /// <summary>Whether this condition holds for <paramref name="fields"/>.</summary>
    public bool Matches(RuleFields fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var field = fields.Field(Field ?? string.Empty);
        var text = field?.Text ?? string.Empty;
        var value = Value?.Trim() ?? string.Empty;
        switch (Operator)
        {
            case ConditionOperator.IsEmpty:
                return string.IsNullOrWhiteSpace(text);
            case ConditionOperator.IsNotEmpty:
                return !string.IsNullOrWhiteSpace(text);
            case ConditionOperator.NotEquals:
                return field is null || Compare(field, value) != 0;
        }

        if (field is null)
        {
            return false;
        }

        return Operator switch
        {
            ConditionOperator.Equals => Compare(field, value) == 0,
            ConditionOperator.Contains => text.Contains(value, StringComparison.OrdinalIgnoreCase),
            ConditionOperator.GreaterThan => Ordered(field, value) is > 0,
            ConditionOperator.LessThan => Ordered(field, value) is < 0,
            _ => false,
        };
    }

    /// <summary>A number written with a point or a comma (<c>1500.5</c>, <c>1500,5</c>, <c>-3</c>); null for anything else.</summary>
    public static decimal? ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var t = text.Trim();
        // one comma and no point: a decimal comma
        if (t.Count(c => c == ',') == 1 && !t.Contains('.', StringComparison.Ordinal))
        {
            t = t.Replace(',', '.');
        }

        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    /// <summary>A yes/no as text (<c>true</c>, <c>ja</c>, <c>yes</c>, <c>1</c> …); null for anything else.</summary>
    public static bool? ParseFlag(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "true" or "ja" or "yes" or "1" => true,
        "false" or "nein" or "no" or "0" => false,
        _ => null,
    };

    /// <summary>0 when the field is the value: yes/no and numbers by their value, text without regard to case.</summary>
    private static int Compare(RuleField field, string value)
    {
        if (field.Flag is { } flag && ParseFlag(value) is { } wanted)
        {
            return flag == wanted ? 0 : 1;
        }

        if (NumberOf(field) is { } number && ParseNumber(value) is { } other)
        {
            return number.CompareTo(other);
        }

        return string.Compare(field.Text, value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The order of field and value: numbers as numbers, else text without regard to case; null for yes/no.</summary>
    private static int? Ordered(RuleField field, string value)
    {
        if (field.Flag is not null)
        {
            return null;
        }

        if (NumberOf(field) is { } number && ParseNumber(value) is { } other)
        {
            return number.CompareTo(other);
        }

        return string.Compare(field.Text, value, StringComparison.OrdinalIgnoreCase);
    }

    private static decimal? NumberOf(RuleField field) => field.Number ?? ParseNumber(field.Text);
}
