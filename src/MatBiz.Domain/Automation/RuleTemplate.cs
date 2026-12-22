using System.Text.RegularExpressions;

namespace MatBiz.Domain.Automation;

/// <summary>
/// The templates of a rule (port of generation 2's <c>WorkflowRunner.Render</c>): a text with placeholders <c>{name}</c> for the fields of the
/// event (<see cref="RuleFields"/>). An unknown field stays as it is, so a mistake in the rule is visible; there is no expression and no script.
/// </summary>
public static partial class RuleTemplate
{
    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9]*)\}")]
    private static partial Regex Placeholder();

    /// <summary>The text of <paramref name="template"/> with the fields of the event, trimmed; an unknown field stays <c>{name}</c>.</summary>
    public static string Render(string? template, IReadOnlyDictionary<string, string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        return string.IsNullOrEmpty(template)
            ? string.Empty
            : Placeholder().Replace(template, m => fields.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value).Trim();
    }

    /// <summary>The names of the placeholders of <paramref name="template"/>, in order, each once.</summary>
    public static IReadOnlyList<string> Placeholders(string? template) =>
        string.IsNullOrEmpty(template)
            ? []
            : [.. Placeholder().Matches(template).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase)];
}
