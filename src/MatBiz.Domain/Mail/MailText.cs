using System.Text;
using System.Text.RegularExpressions;

namespace MatBiz.Domain.Mail;

/// <summary>
/// The placeholders of a mail template (K-20): <c>{Name}</c> in a subject or a text is replaced by the value of <c>Name</c>, the case of the
/// name does not matter. A name without a value stays as it is (so a person sees it in the preview) and <see cref="Unknown"/> reports it. The
/// values are put in once: braces inside a value are never replaced again. Plain text only, no HTML.
/// </summary>
public static partial class MailText
{
    /// <summary>Puts the values into <paramref name="template"/>: <c>{name}</c> becomes <c>values[name]</c> (case ignored); unknown ones stay.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        if (template.Length == 0 || values.Count == 0)
        {
            return template;
        }

        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in values)
        {
            lookup[name] = value ?? string.Empty;
        }

        // one pass over the template: what a value brings is copied, never looked at again
        var result = new StringBuilder(template.Length);
        var last = 0;
        foreach (Match match in Placeholder().Matches(template))
        {
            if (!lookup.TryGetValue(match.Groups[1].Value, out var value))
            {
                continue;
            }

            result.Append(template, last, match.Index - last).Append(value);
            last = match.Index + match.Length;
        }

        return result.Append(template, last, template.Length - last).ToString();
    }

    /// <summary>The placeholders of <paramref name="template"/> (in order, each once, as written) that are not among <paramref name="names"/> (case ignored).</summary>
    public static IReadOnlyList<string> Unknown(string template, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(names);
        var known = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unknown = new List<string>();
        foreach (Match match in Placeholder().Matches(template))
        {
            var name = match.Groups[1].Value;
            if (!known.Contains(name) && seen.Add(name))
            {
                unknown.Add(name);
            }
        }

        return unknown;
    }

    /// <summary>The placeholders <paramref name="template"/> uses, in order, each once (case ignored).</summary>
    public static IReadOnlyList<string> Names(string template) => Unknown(template, []);

    /// <summary>A name in braces: a letter, then letters, digits, <c>_</c> or <c>.</c>.</summary>
    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9_.]{0,63})\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
