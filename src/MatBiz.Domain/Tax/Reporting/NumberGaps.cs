using System.Globalization;
using System.Text.RegularExpressions;

namespace MatBiz.Domain.Tax.Reporting;

/// <summary>A number that is missing between two others.</summary>
/// <param name="First">The first missing number.</param>
/// <param name="Last">The last one; the same for a single number.</param>
/// <param name="Count">How many are missing.</param>
/// <param name="Before">The next number that exists: the gap belongs to the period of its document.</param>
public sealed record NumberGap(string First, string Last, long Count, string Before);

/// <summary>
/// Finds what is missing in the numbers of issued documents without knowing the pattern of the range (it may have changed): numbers of the same shape are cut at the run of digits that
/// counts, which is the one that leaves the fewest series when it is taken out. What lies before the first number of a series is no gap: a company that came from another
/// program starts anywhere.
/// </summary>
public static partial class NumberGaps
{
    /// <summary>The gaps in <paramref name="numbers"/>, in the order of the numbers.</summary>
    public static IReadOnlyList<NumberGap> Find(IEnumerable<string> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        var gaps = new List<NumberGap>();
        foreach (var shape in numbers.Distinct(StringComparer.Ordinal).Select(Cut).Where(n => n.Runs.Count > 0).GroupBy(n => n.Shape, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var list = shape.ToList();

            // the last run wins when two are as good: the counter stands at the end of nearly every pattern
            var counter = Enumerable.Range(0, list[0].Runs.Count)
                .OrderBy(i => list.Select(n => SeriesOf(n, i)).Distinct(StringComparer.Ordinal).Count()).ThenByDescending(i => i).First();
            foreach (var series in list.GroupBy(n => SeriesOf(n, counter), StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var sorted = series.Select(n => (Number: n, Value: long.Parse(n.Runs[counter].Value, NumberStyles.None, CultureInfo.InvariantCulture))).OrderBy(n => n.Value).ToList();
                for (var i = 1; i < sorted.Count; i++)
                {
                    var (before, after) = (sorted[i - 1].Value, sorted[i].Value);
                    if (after - before > 1)
                    {
                        gaps.Add(new NumberGap(With(sorted[i].Number, counter, before + 1), With(sorted[i].Number, counter, after - 1), after - before - 1, sorted[i].Number.Text));
                    }
                }
            }
        }

        return gaps;
    }

    private static CutNumber Cut(string text)
    {
        // more digits than a counter has are part of the shape, not of the counting
        var runs = DigitsRegex().Matches(text).Where(m => m.Length <= 15).ToList();
        return new CutNumber(text, DigitsRegex().Replace(text, "#") + runs.Count.ToString(CultureInfo.InvariantCulture), runs);
    }

    private static string SeriesOf(CutNumber number, int run) => number.Text[..number.Runs[run].Index] + "#" + number.Text[(number.Runs[run].Index + number.Runs[run].Length)..];

    private static string With(CutNumber number, int run, long value)
    {
        var match = number.Runs[run];
        return number.Text[..match.Index] + value.ToString(new string('0', match.Length), CultureInfo.InvariantCulture) + number.Text[(match.Index + match.Length)..];
    }

    [GeneratedRegex(@"[0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex DigitsRegex();

    private sealed record CutNumber(string Text, string Shape, List<Match> Runs);
}
