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
public sealed record RangeNumber(string Number, DateOnly Date, string? Range, string? Pattern)
{
    /// <summary>The counter the number was made of, as the document has it; null for a document from before it was stored.</summary>
    public long? Counter { get; init; }

    /// <summary>The period of that counter (<see cref="NumberPattern.PeriodKey"/> of the pattern of that day); null like <see cref="Counter"/>.</summary>
    public string? Period { get; init; }

    /// <summary>Whether the document says itself how its number was counted.</summary>
    internal bool IsStored => Counter is not null && Period is not null;
}

/// <summary>
/// Finds what is missing in the numbers of issued documents. A document that has the counter and its period (<see cref="RangeNumber.Counter"/>) is judged by them alone, whatever the pattern of its
/// range was or is. The others, from before they were stored, are judged by today's pattern, together with the newer ones, but a gap is told only between two of them: what lies between an old and
/// a new number cannot be proven. The pattern of the range says which digits count and when the counter starts again. A number that does not fit it (the pattern was
/// changed since) is judged by its shape: numbers of the same shape are cut at the run of digits that counts, which is the one that leaves the fewest series when it is taken out. Digits that are the
/// year or the month of every document of the shape never count: they say the series. What lies before the first number of a series is no gap: a company that came from another program starts anywhere.
/// </summary>
public static partial class NumberGaps
{
    /// <summary>What a pattern can write of a date without anything between, the longest first.</summary>
    private static readonly string[] DateForms = ["yyyyMM", "MMyyyy", "yyyy", "yyMM", "MMyy", "yy", "MM"];

    /// <summary>
    /// The gaps in <paramref name="numbers"/>, series by series: those that have their counter, those that fit the pattern of their range, then the rest by its shape.
    /// </summary>
    public static IReadOnlyList<NumberGap> Find(IEnumerable<RangeNumber> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        var all = numbers.DistinctBy(n => (n.Range, n.Number)).ToList();
        var older = all.Where(n => !n.IsStored).ToList();
        var gaps = ByCounter(all.Where(n => n.IsStored), older);
        if (older.Count == 0)
        {
            return gaps;
        }

        var counted = all.Select(n => (Number: n, Count: CounterOf(n))).ToList();
        foreach (var series in counted.Where(n => n.Count is not null)
            .GroupBy(n => (n.Number.Range, Pattern: n.Number.Pattern!, Period: NumberPattern.PeriodKey(n.Number.Pattern!, n.Number.Date)))
            .OrderBy(g => g.Key.Range, StringComparer.Ordinal).ThenBy(g => g.Key.Period, StringComparer.Ordinal))
        {
            var sorted = series.OrderBy(n => n.Count).ToList();
            for (var i = 1; i < sorted.Count; i++)
            {
                var (before, after, next) = (sorted[i - 1].Count!.Value, sorted[i].Count!.Value, sorted[i].Number);
                if (after - before > 1 && !sorted[i - 1].Number.IsStored && !next.IsStored)
                {
                    gaps.Add(new NumberGap(
                        NumberPattern.Format(next.Pattern!, next.Date, before + 1), NumberPattern.Format(next.Pattern!, next.Date, after - 1), after - before - 1, next.Number));
                }
            }
        }

        return [.. gaps, .. ByShape(counted.Where(n => n.Count is null).Select(n => (n.Number.Number, (DateOnly?)n.Number.Date, n.Number.IsStored)))];
    }

    /// <summary>The gaps in <paramref name="numbers"/> of which nobody knows the pattern, in the order of the numbers.</summary>
    public static IReadOnlyList<NumberGap> Find(IEnumerable<string> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        return ByShape(numbers.Select(n => (n, (DateOnly?)null, false)));
    }

    /// <summary>The gaps between numbers that have their counter: one series per range and period. Where one of the <paramref name="older"/> numbers stands, nothing is told.</summary>
    private static List<NumberGap> ByCounter(IEnumerable<RangeNumber> numbers, List<RangeNumber> older)
    {
        var gaps = new List<NumberGap>();
        foreach (var series in numbers.GroupBy(n => (n.Range, n.Period)).OrderBy(g => g.Key.Range, StringComparer.Ordinal).ThenBy(g => g.Key.Period, StringComparer.Ordinal))
        {
            var sorted = series.OrderBy(n => n.Counter).ThenBy(n => n.Number, StringComparer.Ordinal).ToList();
            for (var i = 1; i < sorted.Count; i++)
            {
                var (before, after) = (sorted[i - 1].Counter!.Value, sorted[i].Counter!.Value);
                if (after - before > 1 && !older.Exists(o => o.Range == series.Key.Range && (IsWithin(o, sorted[i], sorted[i - 1]) || IsWithin(o, sorted[i - 1], sorted[i]))))
                {
                    gaps.Add(new NumberGap(Name(sorted[i], sorted[i - 1], before + 1), Name(sorted[i], sorted[i - 1], after - 1), after - before - 1, sorted[i].Number));
                }
            }
        }

        return gaps;
    }

    /// <summary>
    /// How the missing number <paramref name="count"/> before <paramref name="next"/> reads: with the pattern of the range when <paramref name="next"/> was made with it, else written like
    /// <paramref name="next"/>, with its counter taken out. Nobody knows whether <c>10</c> came after <c>09</c> or <c>9</c>, unless <paramref name="previous"/> shows it.
    /// </summary>
    private static string Name(RangeNumber next, RangeNumber previous, long count)
    {
        if (next.Pattern is { } pattern && NumberPattern.Problem(pattern) is null && NumberPattern.Format(pattern, next.Date, next.Counter!.Value) == next.Number)
        {
            return NumberPattern.Format(pattern, next.Date, count);
        }

        if (CounterIn(next, previous) is not { } at)
        {
            return count.ToString(CultureInfo.InvariantCulture);
        }

        return Put(next, at, count, Put(next, at, previous.Counter!.Value, Plain) == previous.Number ? Plain : new string('0', at.End - at.Start));
    }

    private const string Plain = "0";

    /// <summary>Where the counter stands in <paramref name="number"/>, without zeros in front: the digits that lead to <paramref name="neighbour"/>, else the last ones that are no date.</summary>
    private static (int Start, int End)? CounterIn(RangeNumber number, RangeNumber neighbour)
    {
        var digits = number.Counter!.Value.ToString(CultureInfo.InvariantCulture);
        var places = DigitsRegex().Matches(number.Number).Where(m => m.Value.EndsWith(digits, StringComparison.Ordinal)).Reverse()
            .Select(m => (At: (Start: m.Index + m.Length - digits.Length, End: m.Index + m.Length), IsDate: IsDate(m.Value, number.Date))).ToList();
        return places.Count == 0 ? null : places.MinBy(p => LeadsTo(p.At) ? 0 : p.IsDate ? 2 : 1).At;

        bool LeadsTo((int Start, int End) at) =>
            Put(number, at, neighbour.Counter!.Value, Plain) == neighbour.Number || Put(number, at, neighbour.Counter!.Value, new string('0', digits.Length)) == neighbour.Number;
    }

    private static string Put(RangeNumber number, (int Start, int End) at, long count, string format) =>
        number.Number[..at.Start] + count.ToString(format, CultureInfo.InvariantCulture) + number.Number[at.End..];

    /// <summary>Whether <paramref name="older"/> is written like <paramref name="number"/> and counts between it and <paramref name="other"/>.</summary>
    private static bool IsWithin(RangeNumber older, RangeNumber number, RangeNumber other)
    {
        if (CounterIn(number, other) is not { } at)
        {
            return false;
        }

        var (head, tail) = (number.Number[..at.Start].TrimEnd('0'), number.Number[at.End..]);
        return older.Number.Length > head.Length + tail.Length && older.Number.StartsWith(head, StringComparison.Ordinal) && older.Number.EndsWith(tail, StringComparison.Ordinal)
            && long.TryParse(older.Number.AsSpan(head.Length, older.Number.Length - head.Length - tail.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            && count > Math.Min(number.Counter!.Value, other.Counter!.Value) && count < Math.Max(number.Counter!.Value, other.Counter!.Value);
    }

    private static bool IsDate(string digits, DateOnly date) => DateForms.Any(form => date.ToString(form, CultureInfo.InvariantCulture) == digits);

    private static List<NumberGap> ByShape(IEnumerable<(string Number, DateOnly? Date, bool IsStored)> numbers)
    {
        var gaps = new List<NumberGap>();
        foreach (var shape in numbers.DistinctBy(n => n.Number, StringComparer.Ordinal).Select(n => Cut(n.Number, n.Date, n.IsStored)).Where(n => n.Runs.Count > 0).GroupBy(n => n.Shape, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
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
                    if (after - before > 1 && !sorted[i - 1].Number.IsStored && !sorted[i].Number.IsStored)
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

    private static CutNumber Cut(string text, DateOnly? date, bool isStored)
    {
        // more digits than a counter has are part of the shape, not of the counting
        var runs = DigitsRegex().Matches(text).Where(m => m.Length <= 15).ToList();
        return new CutNumber(text, date, DigitsRegex().Replace(text, "#") + runs.Count.ToString(CultureInfo.InvariantCulture), runs, isStored);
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

    private sealed record CutNumber(string Text, DateOnly? Date, string Shape, List<Match> Runs, bool IsStored);

    /// <summary>The run of digits that counts, less the digits at its beginning that are a date.</summary>
    private readonly record struct Counter(int Run, int Skip);
}
