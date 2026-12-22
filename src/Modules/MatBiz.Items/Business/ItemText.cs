using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MatBiz.Items.Business;

/// <summary>
/// The long description of an item as simple formatting, safe by construction (port of generation 2's <c>ProductText</c>): every character is
/// encoded first, then only these marks become HTML: <c>## Heading</c>, <c>- point</c> (a list), <c>**bold**</c>, <c>*italic*</c>, empty
/// lines between paragraphs. No links, no HTML from the text.
/// </summary>
public static partial class ItemText
{
    [GeneratedRegex(@"\*\*(.+?)\*\*", RegexOptions.CultureInvariant)]
    private static partial Regex Bold();

    [GeneratedRegex(@"(?<![\*\w])\*(?!\s)(.+?)(?<!\s)\*(?!\*)", RegexOptions.CultureInvariant)]
    private static partial Regex Italic();

    /// <summary>The HTML of <paramref name="text"/>; empty for none.</summary>
    public static string ToHtml(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var html = new StringBuilder();
        var paragraph = new List<string>();
        var inList = false;
        void Flush()
        {
            if (paragraph.Count > 0)
            {
                html.Append("<p>").Append(string.Join("<br>", paragraph)).Append("</p>");
                paragraph.Clear();
            }
        }

        void CloseList()
        {
            if (inList)
            {
                html.Append("</ul>");
                inList = false;
            }
        }

        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                Flush();
                CloseList();
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("# ", StringComparison.Ordinal))
            {
                Flush();
                CloseList();
                html.Append("<h3>").Append(Inline(line.TrimStart('#').Trim())).Append("</h3>");
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                Flush();
                if (!inList)
                {
                    html.Append("<ul>");
                    inList = true;
                }

                html.Append("<li>").Append(Inline(line[2..].Trim())).Append("</li>");
            }
            else
            {
                CloseList();
                paragraph.Add(Inline(line.Trim()));
            }
        }

        Flush();
        CloseList();
        return html.ToString();
    }

    private static string Inline(string text) => Italic().Replace(Bold().Replace(WebUtility.HtmlEncode(text), "<strong>$1</strong>"), "<em>$1</em>");
}
