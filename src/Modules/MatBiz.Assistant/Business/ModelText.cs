using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MatBiz.Assistant.Business;

/// <summary>What a model wrote, made harmless: it is the text of a stranger, whatever it was asked for. Pure.</summary>
internal static partial class ModelText
{
    /// <summary>The longest text a suggestion has: the shortest of the fields it is for takes that much.</summary>
    public const int MaxLength = 2000;

    /// <summary>What is looked at of an answer: more is no text for a field, and nobody shall keep the server busy with it.</summary>
    private const int MostRead = 40_000;

    /// <summary>How often markup inside markup is taken away; after that every angle bracket goes.</summary>
    private const int MostRounds = 20;

    /// <summary>
    /// A plain text for a field: without thoughts of the model, markup, characters nobody sees, and quotation marks around it, at most <see cref="MaxLength"/> long.
    /// Null when nothing is left.
    /// </summary>
    /// <param name="answer">What the model wrote.</param>
    /// <param name="truncated">Whether it was cut off: then only whole sentences count.</param>
    public static string? Plain(string? answer, bool truncated = false)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            return null;
        }

        (answer, truncated) = answer.Length > MostRead ? (answer[..MostRead], true) : (answer, truncated);
        var text = Thoughts().Replace(answer.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), string.Empty);
        text = Hidden(Fence().Replace(text, string.Empty));

        // as long as something falls away: what is left of "<<b>script>" would be a tag again
        var rounds = 0;
        for (var before = string.Empty; before != text && rounds < MostRounds; rounds++)
        {
            before = text;
            text = Tag().Replace(text, string.Empty);
        }

        if (rounds == MostRounds)
        {
            text = text.Replace("<", string.Empty, StringComparison.Ordinal).Replace(">", string.Empty, StringComparison.Ordinal);
        }

        text = Heading().Replace(text, string.Empty).Replace("**", string.Empty, StringComparison.Ordinal);
        text = Unquoted(BlankLines().Replace(text, "\n\n").Trim());
        if (truncated || text.Length > MaxLength)
        {
            text = WholeSentences(text.Length > MaxLength ? text[..MaxLength] : text);
        }

        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// The JSON object in an answer that may have words, a fence or thoughts around it (after <c>LenientJson</c> of MatRoom); null when there is none. The caller disposes it.
    /// </summary>
    public static JsonDocument? Json(string? answer)
    {
        if (string.IsNullOrEmpty(answer))
        {
            return null;
        }

        var text = Thoughts().Replace(answer, string.Empty);
        var tries = 0;
        for (var start = text.IndexOf('{', StringComparison.Ordinal); start >= 0 && tries < 20; start = text.IndexOf('{', start + 1), tries++)
        {
            if (End(text, start) is { } end)
            {
                try
                {
                    return JsonDocument.Parse(
                        text.AsMemory(start, end - start + 1), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 16 });
                }
                catch (JsonException)
                {
                    // the next brace may begin the object
                }
            }
        }

        return null;
    }

    /// <summary>One line of a value: without characters nobody sees, at most <paramref name="max"/> long; null for none.</summary>
    public static string? Line(string? value, int max)
    {
        if (value is null)
        {
            return null;
        }

        var text = Hidden(value).Replace('\n', ' ').Trim();
        if (text.Length > max)
        {
            text = text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)].TrimEnd();
        }

        return text.Length == 0 ? null : text;
    }

    /// <summary>Without control characters, characters that turn the direction of a text or take no room, and halves of a pair.</summary>
    private static string Hidden(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is '\n')
            {
                clean.Append('\n');
            }
            else if (rune.Value is '\t' or 0xA0)
            {
                clean.Append(' ');
            }
            else if (rune != Rune.ReplacementChar
                && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))
            {
                clean.Append(rune.ToString());
            }
        }

        return clean.ToString();
    }

    private static string Unquoted(string text) =>
        text.Length > 1 && (text[0], text[^1]) is ('"', '"') or ('\u201E', '\u201C') or ('\u201C', '\u201D') or ('\u00BB', '\u00AB') && !text[1..^1].Contains(text[0], StringComparison.Ordinal)
            ? text[1..^1].Trim()
            : text;

    private static string WholeSentences(string text)
    {
        var end = text.LastIndexOfAny(['.', '!', '?', '\n']);
        return end < 0 ? string.Empty : text[..(end + 1)].Trim();
    }

    /// <summary>The brace that closes the one at <paramref name="start"/>, braces in texts left aside.</summary>
    private static int? End(string text, int start)
    {
        var depth = 0;
        var inText = false;
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (inText)
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == '"')
                {
                    inText = false;
                }
            }
            else if (c == '"')
            {
                inText = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}' && --depth == 0)
            {
                return i;
            }
        }

        return null;
    }

    [GeneratedRegex("<think(ing)?>.*?(</think(ing)?>|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Thoughts();

    [GeneratedRegex("^```[^\n]*$", RegexOptions.Multiline | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Fence();

    [GeneratedRegex("</?[A-Za-z!][^<>]*>", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Tag();

    [GeneratedRegex("^#{1,6} +", RegexOptions.Multiline | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Heading();

    [GeneratedRegex("\n[ \n]*\n", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex BlankLines();
}
