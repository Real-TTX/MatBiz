using System.Globalization;
using System.Text.Json.Serialization;

namespace MatBiz.Domain.Tax.Reporting;

/// <summary>How long a period of the VAT return is. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TaxPeriodKind>))]
public enum TaxPeriodKind
{
    /// <summary>A calendar month.</summary>
    Month,

    /// <summary>A calendar quarter.</summary>
    Quarter,
}

/// <summary>A month or a quarter of a calendar year: what a VAT return is about. Its text form (<c>2026-11</c>, <c>2026-Q4</c>) is contract (addresses, API).</summary>
public sealed record TaxPeriod
{
    /// <param name="year">The year, 2000 to 2999.</param>
    /// <param name="kind">Month or quarter.</param>
    /// <param name="number">The month (1 to 12) or the quarter (1 to 4).</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such period.</exception>
    public TaxPeriod(int year, TaxPeriodKind kind, int number)
    {
        if (!Exists(year, kind, number))
        {
            throw new ArgumentOutOfRangeException(nameof(number), $"There is no period {year}/{kind}/{number}.");
        }

        Year = year;
        Kind = kind;
        Number = number;
    }

    /// <summary>The year.</summary>
    public int Year { get; }

    /// <summary>Month or quarter.</summary>
    public TaxPeriodKind Kind { get; }

    /// <summary>The month (1 to 12) or the quarter (1 to 4).</summary>
    public int Number { get; }

    /// <summary>The first day.</summary>
    public DateOnly First => new(Year, Kind == TaxPeriodKind.Month ? Number : ((Number - 1) * 3) + 1, 1);

    /// <summary>The last day.</summary>
    public DateOnly Last => First.AddMonths(Kind == TaxPeriodKind.Month ? 1 : 3).AddDays(-1);

    /// <summary>The period within its year as a return keeps it: <c>M01</c> to <c>M12</c>, <c>Q1</c> to <c>Q4</c>.</summary>
    public string Key => Kind == TaxPeriodKind.Month ? "M" + Number.ToString("00", CultureInfo.InvariantCulture) : "Q" + Number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The period before it.</summary>
    public TaxPeriod Previous => Of(First.AddDays(-1), Kind);

    /// <summary>The period after it.</summary>
    public TaxPeriod Next => Of(Last.AddDays(1), Kind);

    /// <summary>Whether there is a period after it: the years end with 2999.</summary>
    public bool HasNext => Last.Year < 2999 || Last.Month < 12;

    /// <summary>The period of <paramref name="kind"/> that contains <paramref name="day"/>.</summary>
    public static TaxPeriod Of(DateOnly day, TaxPeriodKind kind) => new(day.Year, kind, kind == TaxPeriodKind.Month ? day.Month : ((day.Month - 1) / 3) + 1);

    /// <summary>The period <paramref name="key"/> (<see cref="Key"/>) of <paramref name="year"/>.</summary>
    public static TaxPeriod FromKey(int year, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return new TaxPeriod(year, key[0] == 'M' ? TaxPeriodKind.Month : TaxPeriodKind.Quarter, int.Parse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture));
    }

    /// <summary>Reads <c>2026-11</c> or <c>2026-Q4</c>; false for anything else.</summary>
    public static bool TryParse(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out TaxPeriod? period)
    {
        period = null;
        if (text is not { Length: 7 } || text[4] != '-' || !int.TryParse(text.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            return false;
        }

        var kind = text[5] is 'Q' or 'q' ? TaxPeriodKind.Quarter : TaxPeriodKind.Month;
        if (!int.TryParse(text.AsSpan(kind == TaxPeriodKind.Quarter ? 6 : 5), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || !Exists(year, kind, number))
        {
            return false;
        }

        period = new TaxPeriod(year, kind, number);
        return true;
    }

    /// <summary>Whether the period and <paramref name="other"/> share a day (a month and its quarter).</summary>
    public bool Overlaps(TaxPeriod other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return First <= other.Last && other.First <= Last;
    }

    /// <summary>
    /// The day the return is due: <paramref name="dueDay"/> of the month after the period, a month later with the extension (Dauerfristverlaengerung). A Saturday,
    /// Sunday or holiday does not move it: that day is only later, never earlier. An assumption of the plan (S-04).
    /// </summary>
    public DateOnly DueDate(int dueDay, bool extension)
    {
        var month = Last.AddDays(1).AddMonths(extension ? 1 : 0);
        return new DateOnly(month.Year, month.Month, Math.Clamp(dueDay, 1, DateTime.DaysInMonth(month.Year, month.Month)));
    }

    /// <summary><c>2026-11</c> or <c>2026-Q4</c>.</summary>
    public override string ToString() =>
        Year.ToString("0000", CultureInfo.InvariantCulture) + "-" + (Kind == TaxPeriodKind.Month ? Number.ToString("00", CultureInfo.InvariantCulture) : Key);

    private static bool Exists(int year, TaxPeriodKind kind, int number) => year is >= 2000 and <= 2999 && number >= 1 && number <= (kind == TaxPeriodKind.Month ? 12 : 4);
}
