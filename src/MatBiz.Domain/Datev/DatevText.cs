using System.Globalization;
using System.Text;

namespace MatBiz.Domain.Datev;

/// <summary>
/// Texts for a DATEV file. It is written in windows-1252 (https://developer.datev.de/de/file-formats/details/datev-format/character-set), so a character that set does not have is replaced by the
/// nearest one it has: a file never holds something another program reads as a different character.
/// </summary>
public static class DatevText
{
    /// <summary>The length of "Belegfeld 1" and "Belegfeld 2".</summary>
    public const int ReferenceLength = 36;

    /// <summary>The length of "Buchungstext".</summary>
    public const int BookingTextLength = 60;

    // what windows-1252 has between 0x80 and 0x9F
    private const string Extra =
        "\u20ac\u201a\u0192\u201e\u2026\u2020\u2021\u02c6\u2030\u0160\u2039\u0152\u017d\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u02dc\u2122\u0161\u203a\u0153\u017e\u0178";

    // letters that do not come apart into a letter and an accent
    private static readonly Dictionary<char, string> Letters = new()
    {
        ['\u0141'] = "L", ['\u0142'] = "l", ['\u0110'] = "D", ['\u0111'] = "d", ['\u0131'] = "i", ['\u0126'] = "H", ['\u0127'] = "h", ['\u0166'] = "T", ['\u0167'] = "t",
        ['\u014a'] = "N", ['\u014b'] = "n", ['\u1e9e'] = "SS", ['\u2212'] = "-", ['\u2010'] = "-", ['\u2011'] = "-", ['\u2012'] = "-", ['\u2032'] = "'", ['\u2033'] = "\"",
    };

    /// <summary>
    /// A text as it may stand in the file, not quoted yet: one line, only characters of windows-1252, a comma for a semicolon (as generation 2 wrote it), at most
    /// <paramref name="length"/> characters.
    /// </summary>
    public static string Fit(string? text, int length)
    {
        var result = new StringBuilder();
        foreach (var c in (text ?? string.Empty).Normalize(NormalizationForm.FormC))
        {
            result.Append(One(c));
        }

        var line = string.Join(' ', result.Replace(';', ',').ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return line.Length > length ? line[..length].TrimEnd() : line;
    }

    /// <summary>How a posting text names the day the bank has booked the money: first, so that a long name never cuts it off, and the same in every language.</summary>
    public static string Paid(DateOnly day) => "Bank " + day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// A number for "Belegfeld 1" and "Belegfeld 2": letters, digits and <c>_ $ &amp; % * + - /</c>, at most 36
    /// (https://developer.datev.de/de/file-formats/details/datev-format/format-description/booking-batch). Everything else becomes a hyphen; of a longer one the end stays, for that is what
    /// tells two numbers apart.
    /// </summary>
    public static string Reference(string? number)
    {
        var result = new StringBuilder();
        foreach (var c in Fit(number, int.MaxValue).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            result.Append(char.IsAsciiLetterOrDigit(c) || "_$&%*+-/".Contains(c, StringComparison.Ordinal) ? c : '-');
        }

        var text = result.ToString();
        return text.Length > ReferenceLength ? text[^ReferenceLength..] : text;
    }

    /// <summary>Whether windows-1252 has the character and it is no control character.</summary>
    public static bool Has(char c) => c is >= ' ' and <= '~' or >= '\u00a0' and <= '\u00ff' || Extra.Contains(c, StringComparison.Ordinal);

    private static string One(char c)
    {
        if (c is '\u00a0' or '\u2007' or '\u202f' || char.IsControl(c) || char.IsWhiteSpace(c))
        {
            return " ";
        }

        if (Has(c))
        {
            return c.ToString();
        }

        if (Letters.TryGetValue(c, out var known))
        {
            return known;
        }

        // half of a character beyond the first plane, or something nobody sees
        if (char.IsSurrogate(c))
        {
            return char.IsHighSurrogate(c) ? "?" : string.Empty;
        }

        if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.NonSpacingMark)
        {
            return string.Empty;
        }

        var plain = string.Concat(c.ToString().Normalize(NormalizationForm.FormKD).Where(Has));
        return plain.Length > 0 ? plain : "?";
    }
}
