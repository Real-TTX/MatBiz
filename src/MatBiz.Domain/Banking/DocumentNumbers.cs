using System.Text;
using System.Text.RegularExpressions;
using MatBiz.Domain.Companies;

namespace MatBiz.Domain.Banking;

/// <summary>
/// The number of a document, and whether a purpose names another one. It never says which document is meant: a hit only means that nothing is booked without a
/// person, so it rather finds one too many. Payers often leave the letters out ("2026-0041" for "RE-2026-0041"), so the digits alone count too, for the own number
/// and for others. The patterns are made once, when the first purpose is searched.
/// </summary>
internal sealed partial class DocumentNumbers
{
    /// <summary>A shorter number counts only as a word of its own, and its digits only behind a word for a document: "12" is in every date.</summary>
    private const int Short = 4;

    /// <summary>How many words behind "Rechnung" may stand before the number; a year, a date and "Nr." are none.</summary>
    private const int WordsToNumber = 3;

    /// <summary>How many digits more another number may have: a longer run is a reference of a bank or a time.</summary>
    private const int MoreDigits = 3;

    private const int LongestNumber = 60;

    /// <summary>What stands where a day, an amount or an account was; ";" is where the own number was.</summary>
    private const string Gone = " ~ ";

    private const string Here = " ; ";

    private const string NoDigitBefore = "(?<![0-9])";

    private const string NoDigitBehind = "(?![0-9])";

    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(200);

    /// <summary>Words that say that the number behind them is that of a document.</summary>
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal) { "rg", "rgnr", "rnr", "rech", "re", "renr", "inv", "invnr", "invno" };

    private static readonly HashSet<string> NumberWords = new(StringComparer.Ordinal) { "nr", "nummer", "no" };

    /// <summary>"Auftrag Nr. 12", "Haus Nr. 12": not the number of an invoice.</summary>
    private static readonly HashSet<string> OtherThings = new(StringComparer.Ordinal)
    {
        "kunden", "kunde", "kd", "kdn", "auftrag", "auftrags", "bestell", "bestellung", "konto", "kto", "mandat", "mandats", "vertrag", "vertrags", "artikel", "art", "haus", "tel", "steuer", "ust", "kasse", "filiale",
    };

    private static readonly HashSet<string> Ends = new(StringComparer.Ordinal) { "vom", "von", "v", "am" };

    private readonly string _number;

    /// <summary>The digits without the zeros they begin with: "42" for INV-00042.</summary>
    private readonly string _digits;

    private readonly string _letters;

    private readonly Regex? _own;

    private readonly Regex? _alike;

    private readonly Regex? _alikeApart;

    private readonly Regex? _ownDigits;

    private readonly Regex? _alikeDigits;

    private readonly Regex? _run;

    private readonly Regex? _sameRun;

    /// <param name="number">The number as it is written on the document, folded (<see cref="PaymentMatcher.Fold"/>).</param>
    public DocumentNumbers(string number)
    {
        _number = PaymentMatcher.Compact(number);
        _letters = string.Concat(_number.TakeWhile(char.IsAsciiLetterLower));
        _digits = string.Concat(_number.Where(char.IsAsciiDigit)).TrimStart('0');
        if (_number.Length is 0 or > LongestNumber || (IsDigits && _number.Length < Short))
        {
            return;
        }

        if (!IsDigits)
        {
            // beside the own number the letters must begin a word: "Ware 2026 ..." is none
            _own = Own(_number);
            _alike = Alike(_number, _number.Length < Short ? "(?<![a-z0-9])" : string.Empty);
            _alikeApart = Alike(_number, _number.Length < Short ? "(?<![a-z0-9])" : "(?<![a-z])");
        }

        if (!Plain().IsMatch(number))
        {
            // letters among the digits ("A12-B34"): nobody leaves only some of them out
            return;
        }

        var groups = Groups().Matches(number).Select(m => m.Value).ToList();
        if (groups.Count == 1)
        {
            if (groups[0].Length >= Short)
            {
                _run = Pattern(NoDigitBefore + $"[0-9]{{{groups[0].Length},{(IsDigits ? string.Empty : groups[0].Length + MoreDigits)}}}" + NoDigitBehind);

                // with letters only directly behind the own number: a post code has five digits too
                _sameRun = Pattern((IsDigits ? NoDigitBefore : "(?<=; *)") + $"[0-9]{{{groups[0].Length}}}" + NoDigitBehind);
            }

            if (groups[0].Length >= 7 && Year().IsMatch(groups[0][..4]))
            {
                groups = [groups[0][..4], groups[0][4..]];
            }
        }

        if (groups.Sum(g => g.Length) >= Short)
        {
            // "R2026-0042" and "Nr. 2026-0042" are the own number, "GS-2026-0042" is not
            var between = Between(groups);
            _ownDigits = Pattern("(?:(?<![a-z])(?<letters>[a-z]+)[-/]?)?" + NoDigitBefore + string.Join(between, groups) + NoDigitBehind);
            if (groups.Count > 1)
            {
                var last = groups[^1].Length;

                // "Oktober 2026 1190,00" is an amount, "2026-0041,42" is not
                _alikeDigits = Pattern(NoDigitBefore + string.Join(between, groups.SkipLast(1).Select(Shape))
                    + $"{between}(?:0[0-9]{{{last - 1},{last - 1 + MoreDigits}}}|[1-9][0-9]{{{last - 1},{last - 1 + MoreDigits}}}(?!,[0-9]{{2}}{NoDigitBehind})){NoDigitBehind}");
            }
        }
    }

    private bool IsDigits => _letters.Length == 0 && _number.All(char.IsAsciiDigit);

    /// <summary>Whether <paramref name="purpose"/> (folded) seems to name another document.</summary>
    public bool NamesAnother(string purpose)
    {
        if (purpose.Length == 0)
        {
            return false;
        }

        try
        {
            var rest = _own?.Replace(purpose, Here) ?? purpose;
            var said = rest != purpose;
            rest = Without(rest);
            if ((said ? _alikeApart : _alike)?.IsMatch(rest) == true)
            {
                return true;
            }

            if (_ownDigits is not null)
            {
                foreach (Match match in _ownDigits.Matches(rest))
                {
                    if (match.Groups["letters"] is { Success: true } letters && !IsWord(letters.Value))
                    {
                        return true;
                    }

                    said = true;
                }

                rest = _ownDigits.Replace(rest, Here);
            }

            if (_alikeDigits?.IsMatch(rest) == true || (said ? _sameRun : _run)?.Matches(rest).Any(m => !Year().IsMatch(m.Value)) == true)
            {
                return true;
            }

            return said ? Enumeration().IsMatch(rest) : AfterAWord(rest);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>The text without accounts, days, customer numbers and amounts: their digits are no numbers of documents.</summary>
    private static string Without(string text)
    {
        text = GermanIban().Replace(text, Gone);
        text = LongWord().Replace(text, m => Iban.IsValid(m.Value) ? Gone : m.Value);
        text = Day().Replace(text, Gone);
        text = Labelled().Replace(text, Gone);
        return Money().Replace(text, Gone);
    }

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.CultureInvariant, Limit);

    /// <summary>What may stand between the groups of digits: anything for a year and a longer number, else only a dash, a slash or a dot.</summary>
    private static string Between(List<string> groups) => Year().IsMatch(groups[0]) && groups[^1].Length >= 3 ? "[^a-z0-9;~]{0,3}" : "[-/.]?";

    /// <summary>Another group of the same kind: a year for a year, else as many digits.</summary>
    private static string Shape(string group) => Year().IsMatch(group) ? "(?:19|20)[0-9]{2}" : $"[0-9]{{{group.Length}}}";

    /// <summary>The number itself with its letters, whatever separates its characters, and no longer number that only begins with it.</summary>
    private static Regex Own(string number)
    {
        var (before, after) = number.Length < Short ? ("(?<![a-z0-9])", "(?![a-z0-9])") : (char.IsAsciiDigit(number[0]) ? NoDigitBefore : string.Empty, char.IsAsciiDigit(number[^1]) ? NoDigitBehind : string.Empty);
        return Pattern(before + string.Join("[^a-z0-9]*", number.Select(c => c.ToString())) + after);
    }

    /// <summary>Another number of the same kind: the same letters with as many digits or more.</summary>
    private static Regex Alike(string number, string before)
    {
        var pattern = new StringBuilder(before);
        for (var i = 0; i < number.Length; i++)
        {
            pattern.Append(i == 0 ? string.Empty : "[^a-z0-9;~]{0,3}").Append(char.IsAsciiDigit(number[i]) ? "[0-9]" : number[i].ToString());
        }

        return Pattern(pattern.ToString());
    }

    /// <summary>Whether letters directly before the digits say no more than that a number follows, or are those of the number itself.</summary>
    private bool IsWord(string letters) => letters == _letters || Words.Contains(letters) || letters == "r" || NumberWords.Contains(letters) || DocumentWord().IsMatch(letters);

    private bool IsOwn(string digits) => digits.TrimStart('0') == _digits;

    /// <summary>"Rechnung 4711", "Rg.Nr. 12", "Nr. 12", "RE4711": a word for a document and a number that is not the own one.</summary>
    private bool AfterAWord(string text)
    {
        var tokens = Tokens().Matches(text).Select(m => m.Value).ToList();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (Glued().Match(tokens[i]) is { Success: true } glued && !IsOwn(glued.Groups["digits"].Value))
            {
                return true;
            }

            var word = Words.Contains(tokens[i]) || DocumentWord().IsMatch(tokens[i]) || (NumberWords.Contains(tokens[i]) && (i == 0 || !OtherThings.Contains(tokens[i - 1])));
            if (!word)
            {
                continue;
            }

            var words = 0;
            for (var next = i + 1; next < tokens.Count && words < WordsToNumber; next++)
            {
                var token = tokens[next];
                if (Ends.Contains(token))
                {
                    // "vom 03.10.2026 Nr. 12" goes on behind the day, "von Studio 54" does not
                    if (next + 1 < tokens.Count && tokens[next + 1] == "~")
                    {
                        continue;
                    }

                    break;
                }

                if (token == ";")
                {
                    break;
                }

                if (token == "~" || NumberWords.Contains(token) || Year().IsMatch(token))
                {
                    continue;
                }

                if (token.Any(char.IsAsciiDigit))
                {
                    if (!IsOwn(token))
                    {
                        return true;
                    }

                    break;
                }

                words++;
            }
        }

        return false;
    }

    [GeneratedRegex("[a-z0-9]+|[~;]")]
    private static partial Regex Tokens();

    [GeneratedRegex("[0-9]+")]
    private static partial Regex Groups();

    /// <summary>A number whose digits stand together behind its letters.</summary>
    [GeneratedRegex("^[^0-9]*[0-9]+([^a-z0-9]+[0-9]+)*[^a-z0-9]*$")]
    private static partial Regex Plain();

    [GeneratedRegex("^(rechn|invoice|faktura|beleg)[a-z]*$")]
    private static partial Regex DocumentWord();

    [GeneratedRegex("^(rechnung|rechnungsnr|rechnr|rech|rg|rgnr|rnr|re|renr|inv|invoice|nr)(?<digits>[0-9]+)$")]
    private static partial Regex Glued();

    [GeneratedRegex("^(19|20)[0-9]{2}$")]
    private static partial Regex Year();

    [GeneratedRegex("(?<![a-z0-9])de[0-9]{2}( ?[0-9]{4}){4} ?[0-9]{2}(?![a-z0-9])")]
    private static partial Regex GermanIban();

    [GeneratedRegex("(?<![a-z0-9])[a-z]{2}[0-9]{2}[a-z0-9]{11,30}(?![a-z0-9])")]
    private static partial Regex LongWord();

    /// <summary>"03.10.2026", "3.10.", "3. Oktober 2026", "2026-10-03"; not a number with letters or a dash before it.</summary>
    [GeneratedRegex(@"(?<![0-9.]|[a-z0-9][-/]|[a-z])(?:(?:0?[1-9]|[12][0-9]|3[01])\. ?(?:(?:0?[1-9]|1[0-2])\.(?: ?(?:19|20)[0-9]{2}(?![-/]?[0-9])|[0-9]{2})?|(?:jan|feb|maerz|mrz|apr|mai|jun|jul|aug|sep|okt|nov|dez)[a-z]*\.?(?: ?(?:19|20)[0-9]{2}(?![-/]?[0-9]))?)|(?:19|20)[0-9]{2}-(?:0[1-9]|1[0-2])-(?:0[1-9]|[12][0-9]|3[01]))(?![0-9])")]
    private static partial Regex Day();

    /// <summary>"Kundennr. 10815", "Kd.-Nr. K-10815", "Mandat M-2026-0815": numbers that say what they are.</summary>
    [GeneratedRegex("(?<![a-z])(?:(?:(?:kunden|kdn|kd|mitglieds?|vertrags?|mandats?|glaeubiger|konto|kto)[ .-]{0,2}(?:nr|nummer|no|id|referenz|ref)|mandat|mref|cred|blz)[ .:+#-]{0,4}(?!(?:re|rg|rnr|rech|rechn[a-z]*|inv)[^a-z])[a-z]{0,6}-?[0-9][a-z0-9]*(?:[-.][a-z0-9]*[0-9][a-z0-9]*)*|(?:kunde|kd)[ .:]{0,3}[0-9]+(?![-/.]?[a-z0-9]))")]
    private static partial Regex Labelled();

    /// <summary>"1.190,00 EUR", "100 Euro", "EUR 119,00": an amount that says its currency.</summary>
    [GeneratedRegex("(?<![0-9a-z.,]|[0-9a-z][-/])(?:[0-9][0-9.]*[.,][0-9]{2} ?(?:euro?(?![a-z])|\u20ac)|[1-9][0-9]{0,2}(?:\\.[0-9]{3})* ?(?:euro?(?![a-z])|\u20ac)(?! ?[0-9]))|(?:(?<![a-z])euro?|\u20ac) ?[0-9][0-9.]*[.,][0-9]{2}(?![0-9])")]
    private static partial Regex Money();

    /// <summary>"; + 0043", "; und 0044", "; 0043": a list goes on behind the own number.</summary>
    [GeneratedRegex("; *(?:(?:,|\\+|&|/|-|und\\b|u\\b|bis\\b) *(?!(19|20)[0-9]{2}\\b)[0-9]{2,}(?![0-9]*(\\.[0-9]|,[0-9]{2}(?![0-9])))|0[0-9]{2,})")]
    private static partial Regex Enumeration();
}
