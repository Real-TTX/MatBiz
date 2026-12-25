namespace MatBiz.Domain.Tracking;

/// <summary>A part of a batch that moves.</summary>
/// <param name="Number">The number of the batch.</param>
/// <param name="Quantity">How much of it, without a sign.</param>
/// <param name="BestBefore">Its best before date, where one is named.</param>
public sealed record BatchPart(string Number, decimal Quantity, DateOnly? BestBefore = null);

/// <summary>What is there of a batch, for a suggestion.</summary>
/// <param name="Number">Its number.</param>
/// <param name="OnHand">What is there.</param>
/// <param name="BestBefore">Its best before date.</param>
/// <param name="IsBlocked">Whether it is blocked.</param>
public sealed record BatchStock(string Number, decimal OnHand, DateOnly? BestBefore, bool IsBlocked);

/// <summary>What is wrong with the numbers of a quantity.</summary>
public enum TrackingProblemKind
{
    /// <summary>Fewer numbers than pieces, or the parts give less than the quantity.</summary>
    Missing = 0,

    /// <summary>More numbers than pieces, or the parts give more than the quantity.</summary>
    TooMany = 1,

    /// <summary>A serial number comes twice.</summary>
    Twice = 2,

    /// <summary>A quantity with places cannot have serial numbers.</summary>
    NotWhole = 3,

    /// <summary>A part of nothing or less.</summary>
    NoQuantity = 4,

    /// <summary>A part without a batch, or a number with characters nobody can read.</summary>
    NoNumber = 5,

    /// <summary>A number that is too long.</summary>
    TooLong = 6,
}

/// <summary>A problem and what it is about.</summary>
/// <param name="Kind">What is wrong.</param>
/// <param name="Number">The number it is about; null for the quantity as a whole.</param>
/// <param name="Quantity">How much is missing or too much.</param>
/// <param name="Row">Which of the numbers or parts it is about, from 0; null for the quantity as a whole.</param>
public sealed record TrackingProblem(TrackingProblemKind Kind, string? Number = null, decimal Quantity = 0m, int? Row = null);

/// <summary>What to take for a quantity.</summary>
/// <param name="Parts">The batches, in the order they are taken.</param>
/// <param name="Missing">What no batch covers.</param>
public sealed record BatchSuggestion(IReadOnlyList<BatchPart> Parts, decimal Missing);

/// <summary>
/// The rules of serial numbers and batches (E-02), without a database: reading a list of numbers, whether they fit a quantity, what to take first and when
/// something expires. A best before date is good on its own day still; the day after it is over.
/// </summary>
public static class TrackingRules
{
    /// <summary>The longest serial number.</summary>
    public const int SerialLength = 100;

    /// <summary>The longest number of a batch.</summary>
    public const int BatchLength = 60;

    /// <summary>The most serial numbers of one line.</summary>
    public const int MaxSerials = 5000;

    /// <summary>A number as it is kept: without blanks around it, those inside as one; null for none.</summary>
    public static string? Clean(string? number) =>
        string.IsNullOrWhiteSpace(number) ? null : string.Join(' ', number.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Whether a number has nothing but characters that can be read and kept: a scanner that is set up wrongly sends control characters.</summary>
    public static bool IsReadable(string number)
    {
        ArgumentNullException.ThrowIfNull(number);
        return !number.Any(char.IsControl);
    }

    /// <summary>The numbers of a text with one in each line, as a scanner writes them; empty lines count for nothing, and what comes twice stays twice.</summary>
    public static IReadOnlyList<string> Lines(string? text) =>
        text is null ? [] : [.. text.Split('\n').Select(Clean).OfType<string>()];

    /// <summary>What is wrong with <paramref name="numbers"/> for <paramref name="quantity"/> pieces (its sign does not matter); empty when they fit.</summary>
    public static IReadOnlyList<TrackingProblem> CheckSerials(decimal quantity, IReadOnlyList<string> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        var pieces = Math.Abs(quantity);
        if (pieces != decimal.Truncate(pieces))
        {
            return [new TrackingProblem(TrackingProblemKind.NotWhole, null, pieces)];
        }

        var problems = new List<TrackingProblem>();
        for (var row = 0; row < numbers.Count; row++)
        {
            if (NumberProblem(numbers[row], SerialLength) is { } kind)
            {
                problems.Add(new TrackingProblem(kind, numbers[row], Row: row));
            }
        }

        problems.AddRange(numbers.GroupBy(n => n, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => new TrackingProblem(TrackingProblemKind.Twice, g.Key, g.Count())));
        var difference = pieces - numbers.Count;
        if (difference != 0m)
        {
            problems.Add(new TrackingProblem(difference > 0m ? TrackingProblemKind.Missing : TrackingProblemKind.TooMany, null, Math.Abs(difference)));
        }

        return problems;
    }

    /// <summary>What is wrong with <paramref name="parts"/> for <paramref name="quantity"/> (its sign does not matter); empty when they give it exactly.</summary>
    public static IReadOnlyList<TrackingProblem> CheckBatches(decimal quantity, IReadOnlyList<BatchPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var problems = new List<TrackingProblem>();
        for (var row = 0; row < parts.Count; row++)
        {
            var part = parts[row];
            if (NumberProblem(part.Number, BatchLength) is { } kind)
            {
                problems.Add(new TrackingProblem(kind, part.Number, part.Quantity, row));
            }
            else if (part.Quantity <= 0m)
            {
                problems.Add(new TrackingProblem(TrackingProblemKind.NoQuantity, part.Number, part.Quantity, row));
            }
        }

        var difference = Math.Abs(quantity) - parts.Sum(p => p.Quantity);
        if (difference != 0m)
        {
            problems.Add(new TrackingProblem(difference > 0m ? TrackingProblemKind.Missing : TrackingProblemKind.TooMany, null, Math.Abs(difference)));
        }

        return problems;
    }

    private static TrackingProblemKind? NumberProblem(string number, int length) =>
        Clean(number) is not { } clean || !IsReadable(clean) ? TrackingProblemKind.NoNumber : clean.Length > length ? TrackingProblemKind.TooLong : null;

    /// <summary>The parts with each batch once, in the order they came.</summary>
    public static IReadOnlyList<BatchPart> Merge(IEnumerable<BatchPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return [.. parts.GroupBy(p => p.Number, StringComparer.Ordinal).Select(g => new BatchPart(g.Key, g.Sum(p => p.Quantity), g.Select(p => p.BestBefore).FirstOrDefault(d => d is not null)))];
    }

    /// <summary>
    /// What to take for <paramref name="quantity"/>: the batch that expires first comes first (one without a date last), then by number. A blocked or empty batch is
    /// never proposed, one whose date is over only with <paramref name="allowExpired"/>. Without <paramref name="earliestFirst"/> the order given counts.
    /// </summary>
    public static BatchSuggestion Suggest(IEnumerable<BatchStock> stock, decimal quantity, DateOnly today, bool allowExpired, bool earliestFirst = true)
    {
        ArgumentNullException.ThrowIfNull(stock);
        var usable = stock.Where(b => !b.IsBlocked && b.OnHand > 0m && (allowExpired || !IsExpired(b.BestBefore, today)));
        if (earliestFirst)
        {
            usable = usable.OrderBy(b => b.BestBefore ?? DateOnly.MaxValue).ThenBy(b => b.Number, StringComparer.Ordinal);
        }

        var left = Math.Abs(quantity);
        var parts = new List<BatchPart>();
        foreach (var batch in usable)
        {
            if (left <= 0m)
            {
                break;
            }

            var take = Math.Min(left, batch.OnHand);
            parts.Add(new BatchPart(batch.Number, take, batch.BestBefore));
            left -= take;
        }

        return new BatchSuggestion(parts, left);
    }

    /// <summary>Whether a best before date is over on <paramref name="today"/>.</summary>
    public static bool IsExpired(DateOnly? bestBefore, DateOnly today) => bestBefore is { } day && day < today;

    /// <summary>The days until a best before date; below zero once it is over, null without one.</summary>
    public static int? DaysLeft(DateOnly? bestBefore, DateOnly today) => bestBefore is { } day ? day.DayNumber - today.DayNumber : null;

    /// <summary>Whether a best before date comes within <paramref name="days"/> days, or is over.</summary>
    public static bool ExpiresWithin(DateOnly? bestBefore, DateOnly today, int days) => DaysLeft(bestBefore, today) is { } left && left <= days;
}
