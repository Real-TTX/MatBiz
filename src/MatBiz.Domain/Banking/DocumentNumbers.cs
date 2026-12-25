using System.Text;
using System.Text.RegularExpressions;

namespace MatBiz.Domain.Banking;

/// <summary>
/// Looks for numbers of other documents in the purpose of a booking. It never says which document is meant: a hit only means that nothing is booked without a
/// person, so it rather finds one too many.
/// </summary>
internal static partial class DocumentNumbers
{
    /// <summary>A shorter number counts only as a word of its own, and one of digits only behind a word for a document: "12" is in every date.</summary>
    private const int Short = 4;

    /// <summary>How many words behind "Rechnung" may stand before the number.</summary>
    private const int WordsToNumber = 3;

    private const int LongestNumber = 60;

    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(200);

    private static readonly HashSet<string> Words = new(StringComparer.Ordinal) { "rg", "rgnr", "rnr", "re", "renr", "inv", "invnr", "invno" };

    private static readonly HashSet<string> Ends = new(StringComparer.Ordinal) { "vom", "von", "v", "am" };

    /// <summary>Whether <paramref name="purpose"/> (folded) seems to name another document than the one with <paramref name="number"/> (compact).</summary>
    public static bool NamesAnother(string purpose, string number)
    {
        if (purpose.Length == 0)
        {
            return false;
        }

        try
        {
            var rest = purpose;
            var said = false;
            if (number.Length is > 0 and <= LongestNumber && (number.Length >= Short || !number.All(char.IsAsciiDigit)))
            {
                // ";" keeps the words on both sides of the number apart and marks where it stood
                rest = Own(number).Replace(purpose, " ; ");
                said = rest != purpose;
                if (Alike(number, said).IsMatch(rest))
                {
                    return true;
                }
            }

            return said ? Enumeration().IsMatch(rest) : AfterAWord(rest, number);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>The number itself, whatever separates its characters, and no longer number that only begins with it.</summary>
    private static Regex Own(string number)
    {
        var (before, after) = number.Length < Short ? ("(?<![a-z0-9])", "(?![a-z0-9])") : (char.IsAsciiDigit(number[0]) ? "(?<![0-9])" : string.Empty, char.IsAsciiDigit(number[^1]) ? "(?![0-9])" : string.Empty);
        return new(before + string.Join("[^a-z0-9]*", number.Select(c => c.ToString())) + after, RegexOptions.CultureInvariant, Limit);
    }

    /// <summary>
    /// Another number of the same kind: the same letters with as many digits or more. A number of digits only is looked for as one run: any run that long when the
    /// own number is not there, one of exactly its length beside it.
    /// </summary>
    private static Regex Alike(string number, bool said)
    {
        if (number.All(char.IsAsciiDigit))
        {
            return new($"(?<![0-9])[0-9]{{{number.Length}{(said ? string.Empty : ",")}}}(?![0-9])", RegexOptions.CultureInvariant, Limit);
        }

        const string Between = "[^a-z0-9]{0,3}";
        var pattern = new StringBuilder(number.Length < Short ? "(?<![a-z0-9])" : said ? "(?<![a-z])" : string.Empty);
        for (var i = 0; i < number.Length; i++)
        {
            pattern.Append(i == 0 ? string.Empty : Between).Append(char.IsAsciiDigit(number[i]) ? "[0-9]" : number[i].ToString());
        }

        return new(pattern.ToString(), RegexOptions.CultureInvariant, Limit);
    }

    /// <summary>"Rechnung 4711", "Rg.Nr. 12", "RE4711": a word for a document and a number that is not the own one.</summary>
    private static bool AfterAWord(string text, string number)
    {
        var tokens = Tokens().Matches(text).Select(m => m.Value).ToList();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] != number && Glued().IsMatch(tokens[i]))
            {
                return true;
            }

            if (!Words.Contains(tokens[i]) && !DocumentWord().IsMatch(tokens[i]))
            {
                continue;
            }

            // the first of them with a digit is the number; a year alone is none ("Rechnung 2026")
            var next = tokens.Skip(i + 1).Take(WordsToNumber).TakeWhile(t => !Ends.Contains(t)).FirstOrDefault(t => t.Any(char.IsAsciiDigit) && !Year().IsMatch(t));
            if (next is not null && next.TrimStart('0') != number.TrimStart('0'))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex Tokens();

    [GeneratedRegex("^(rechn|invoice|faktura|beleg)[a-z]*$")]
    private static partial Regex DocumentWord();

    [GeneratedRegex("^(rechnung|rechnungsnr|rechnr|rg|rgnr|rnr|re|renr|inv|invoice)[0-9]+$")]
    private static partial Regex Glued();

    [GeneratedRegex("^(19|20)[0-9]{2}$")]
    private static partial Regex Year();

    /// <summary>"; + 0043", "; und 0044": a list goes on behind the own number.</summary>
    [GeneratedRegex("; *(,|\\+|&|/|-|und\\b|u\\b|bis\\b) *(?!(19|20)[0-9]{2}\\b)[0-9]{2,}(?![0-9]*(\\.[0-9]|,[0-9]{2}(?![0-9])))")]
    private static partial Regex Enumeration();
}
