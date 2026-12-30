using System.Text.RegularExpressions;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Documents.Dispatch;

/// <summary>
/// The text of a mail with a document (V-11): a line of the template that names a placeholder without a value is left out ("Bitte zahlen Sie bis {DueDate}" of
/// an invoice without a due date), and <c>{Link}</c> stays until the link is made.
/// </summary>
internal static partial class DispatchText
{
    /// <summary>The placeholder of the link, as it stands in a proposal.</summary>
    public const string Link = "{Link}";

    /// <summary>What stands for a value that is not there; no text has it.</summary>
    public const string Missing = "\u0001";

    /// <summary>What a template of a document may use, with the values of its preview.</summary>
    public static IReadOnlyList<(string Name, string Example)> Placeholders { get; } =
    [
        // the preview shows the name of its template instead
        (MailTemplateService.TitlePlaceholder, "Rechnung"),
        ("Number", "RE-2026-0431"),
        ("Customer", "Hotel Seeblick GmbH"),
        ("Amount", "3.867,50 \u20ac"),
        ("Date", "17.10.2026"),
        ("DueDate", "31.10.2026"),
        ("ValidUntil", "14.11.2026"),
        ("Company", "Klangwerk HiFi GmbH"),
        ("Link", "https://matbiz.example/s/\u2026"),
    ];

    /// <summary>A subject: what is not there is left out.</summary>
    public static string Subject(string rendered) => Blanks().Replace(rendered.Replace(Missing, string.Empty, StringComparison.Ordinal), " ").Trim();

    /// <summary>A text without the lines that name something that is not there.</summary>
    public static string Body(string rendered) => Without(rendered, Missing);

    /// <summary>
    /// The text with the link: at its place, or as a paragraph of its own before the last one (the greeting) when the text names none.
    /// </summary>
    public static string WithLink(string body, string url, string language)
    {
        if (body.Contains(Link, StringComparison.OrdinalIgnoreCase))
        {
            return body.Replace(Link, url, StringComparison.OrdinalIgnoreCase);
        }

        var line = Text.In(language, "doc.Mail.Link", url);
        var text = body.TrimEnd();
        if (text.Length == 0)
        {
            return line;
        }

        var last = text.LastIndexOf("\n\n", StringComparison.Ordinal);
        return last < 0 ? text + "\n\n" + line : text[..last] + "\n\n" + line + text[last..];
    }

    /// <summary>The text without the lines of the link.</summary>
    public static string WithoutLink(string body) => Without(body, Link);

    private static string Without(string text, string mark)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        return lines.Any(l => l.Contains(mark, StringComparison.OrdinalIgnoreCase))
            ? Gaps().Replace(string.Join('\n', lines.Where(l => !l.Contains(mark, StringComparison.OrdinalIgnoreCase))), "\n\n").Trim()
            : string.Join('\n', lines);
    }

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex Gaps();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex Blanks();
}
