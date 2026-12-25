using System.Globalization;
using System.Text.RegularExpressions;
using MatBill.Domain.Billing;

namespace MatBiz.Domain.Tax.Reporting;

/// <summary>A number that is missing between two others.</summary>
/// <param name="First">The first missing number.</param>
/// <param name="Last">The last one; the same for a single number.</param>
/// <param name="Count">How many are missing.</param>
/// <param name="Before">The next number that exists: the gap belongs to the period of its document.</param>
public sealed record NumberGap(string First, string Last, long Count, string Before);

/// <summary>A number of an issued document with what says how it was counted.</summary>
/// <param name="Number">The number.</param>
/// <param name="Date">The date of the document: it says the period of the counter.</param>
/// <param name="Range">The number range it was taken from; null when nobody knows.</param>
/// <param name="Pattern">The pattern the range has now (<c>RE-{YYYY}-{NNNN}</c>); null for none.</param>
public sealed record RangeNumber(string Number, DateOnly Date, string? Range, string? Pattern);

/// <summary>
/// Finds what is missing in the numbers of issued documents. The pattern of the range says which digits count and when the counter starts again. A number that does not fit it (the pattern was
/// changed since) is judged by its shape: numbers of the same shape are cut at the run of digits that counts, which is the one that leaves the fewest series when it is taken out. Digits that are the
/// year or the month of every document of the shape never count: they say the series. What lies before the first number of a series is no gap: a company that came from another program starts anywhere.
/// </summary>
public static partial class NumberGaps
{
    /// <summary>What a pattern can write of a date without anything between, the longest first.</summary>
    private static readonly string[] DateForms = ["yyyyMM", "MMyyyy", "yyyy", "yyMM", "MMyy", "yy", "MM"];

    /// <summary>The gaps in <paramref name="numbers"/>, series by series: those that fit the pattern of their range, then the rest by its shape.</summary>
    public static IReadOnlyList<NumberGap> Find(IEnumerable<RangeNumber> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        var counted = numbers.DistinctBy(n => (n.Range, n.Number)).Select(n => (Number: n, Count: CounterOf(n))).ToList();
        var gaps = new List<NumberGap>();
        foreach (var series in counted.Where(n => n.Count is not null)
            .GroupBy(n => (n.Number.Range, Pattern: n.Number.Pattern!, Period: NumberPattern.PeriodKey(n.Number.Pattern!, n.Number.Date)))
            .OrderBy(g => g.Key.Range, StringComparer.Ordinal).ThenBy(g => g.Key.Period, StringComparer.Ordinal))
        {
            var sorted = series.OrderBy(n => n.Count).ToList();
            for (var i = 1; i < sorted.Count; i++)
            {
                var (before, after, next) = (sorted[i - 1].Count!.Value, sorted[i].Count!.Value, sorted[i].Number);
                if (after - before > 1)
                {
                    gaps.Add(new NumberGap(
                        NumberPattern.Format(next.Pattern!, next.Date, before + 1), NumberPattern.Format(next.Pattern!, next.Date, after - 1), after - before - 1, next.Number));
                }
            }
        }

        return [.. gaps, .. ByShape(counted.Where(n => n.Count is null).Select(n => (n.Number.Number, (DateOnly?)n.Number.Date)))];
    }

    /// <summary>The gaps in <paramref name="numbers"/> of which nobody knows the pattern, in the order of the numbers.</summary>
    public static IReadOnlyList<NumberGap> Find(IEnumerable<string> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        return ByShape(numbers.Select(n => (n, (DateOnly?)null)));
    }

    private static List<NumberGap> ByShape(IEnumerable<(string Number, DateOnly? Date)> numbers)
    {
        var gaps = new List<NumberGap>();
        foreach (var shape in numbers.DistinctBy(n => n.Number, StringComparer.Ordinal).Select(n => Cut(n.Number, n.Date)).Where(n => n.Runs.Count > 0).GroupBy(n => n.Shape, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var list = shape.ToList();

            // the last run wins when two are as good: the counter stands at the end of nearly every pattern
            var last = list[0].Runs.Count - 1;
            var counter = Enumerable.Range(0, last + 1)
                .Select(run => (Run: run, Date: DateDigits(list, run))).Where(c => c.Date is not null).Select(c => new Counter(c.Run, c.Date!.Value))
                .OrderBy(c => list.Select(n => SeriesOf(n, c)).Distinct(StringComparer.Ordinal).Count()).ThenByDescending(c => c.Run)
                .FirstOrDefault(new Counter(last, 0)); // every number counts somewhere, even where all its digits could be a date
            foreach (var series in list.GroupBy(n => SeriesOf(n, counter), StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var sorted = series.Select(n => (Number: n, Value: long.Parse(n.Runs[counter.Run].ValueSpan[counter.Skip..], NumberStyles.None, CultureInfo.InvariantCulture))).OrderBy(n => n.Value).ToList();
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

    /// <summary>The counter in a number of its range; null when it does not fit the pattern on its date.</summary>
    private static long? CounterOf(RangeNumber number)
    {
        if (number.Pattern is not { } pattern || NumberPattern.Problem(pattern) is not null)
        {
            return null;
        }

        // the date of the document says year and month: only the counter is read from the number
        var token = CounterRegex().Match(pattern);
        var before = NumberPattern.Format(pattern[..token.Index], number.Date, 0);
        var after = NumberPattern.Format(pattern[(token.Index + token.Length)..], number.Date, 0);
        if (number.Number.Length <= before.Length + after.Length || !number.Number.StartsWith(before, StringComparison.Ordinal) || !number.Number.EndsWith(after, StringComparison.Ordinal))
        {
            return null;
        }

        return long.TryParse(number.Number.AsSpan(before.Length, number.Number.Length - before.Length - after.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            && NumberPattern.Format(pattern, number.Date, count) == number.Number ? count : null;
    }

    /// <summary>
    /// How many digits the run <paramref name="run"/> begins with that are year or month of the document in every number of <paramref name="shape"/>; null when the whole run is that, so it is no counter.
    /// </summary>
    private static int? DateDigits(List<CutNumber> shape, int run)
    {
        foreach (var form in DateForms)
        {
            if (!shape.TrueForAll(n => n.Date is { } date && n.Runs[run].ValueSpan.StartsWith(date.ToString(form, CultureInfo.InvariantCulture), StringComparison.Ordinal)))
            {
                continue;
            }

            if (shape.TrueForAll(n => n.Runs[run].Length == form.Length))
            {
                return null;
            }

            if (shape.TrueForAll(n => n.Runs[run].Length > form.Length))
            {
                return form.Length;
            }
        }

        return 0;
    }

    private static CutNumber Cut(string text, DateOnly? date)
    {
        // more digits than a counter has are part of the shape, not of the counting
        var runs = DigitsRegex().Matches(text).Where(m => m.Length <= 15).ToList();
        return new CutNumber(text, date, DigitsRegex().Replace(text, "#") + runs.Count.ToString(CultureInfo.InvariantCulture), runs);
    }

    private static string SeriesOf(CutNumber number, Counter counter) => Put(number, counter, "#");

    private static string With(CutNumber number, Counter counter, long value) =>
        Put(number, counter, value.ToString(new string('0', number.Runs[counter.Run].Length - counter.Skip), CultureInfo.InvariantCulture));

    private static string Put(CutNumber number, Counter counter, string text)
    {
        var match = number.Runs[counter.Run];
        return number.Text[..(match.Index + counter.Skip)] + text + number.Text[(match.Index + match.Length)..];
    }

    [GeneratedRegex(@"[0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex DigitsRegex();

    [GeneratedRegex(@"\{N+\}", RegexOptions.CultureInvariant)]
    private static partial Regex CounterRegex();

    private sealed record CutNumber(string Text, DateOnly? Date, string Shape, List<Match> Runs);

    /// <summary>The run of digits that counts, less the digits at its beginning that are a date.</summary>
    private readonly record struct Counter(int Run, int Skip);
}
