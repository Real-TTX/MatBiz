using MatBill.Domain.Billing;
using MatBiz.Domain.Subscriptions;

namespace MatBiz.Domain.Tests.Subscriptions;

/// <summary>From which day a series counts that goes on from somewhere else than its beginning (E-04).</summary>
public class SeriesAnchorTests
{
    private static DateOnly Day(string day) => DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-01-31", RecurrenceInterval.Monthly, "2026-02-28", true)]
    [InlineData("2026-01-31", RecurrenceInterval.Monthly, "2026-03-28", false)]
    [InlineData("2026-01-31", RecurrenceInterval.Monthly, "2026-01-31", true)]
    [InlineData("2026-01-31", RecurrenceInterval.Monthly, "2025-12-31", false)]
    [InlineData("2026-01-05", RecurrenceInterval.Weekly, "2026-01-19", true)]
    [InlineData("2026-01-05", RecurrenceInterval.Weekly, "2026-01-20", false)]
    [InlineData("2026-01-15", RecurrenceInterval.Yearly, "2027-01-15", true)]
    public void A_day_belongs_to_a_series_or_not(string anchor, RecurrenceInterval interval, string day, bool belongs) =>
        Assert.Equal(belongs, SeriesAnchor.Has(Day(anchor), interval, Day(day)));

    [Theory]
    // the day itself, when its month has room for the day of the series
    [InlineData("2026-07-15", RecurrenceInterval.Yearly, 15, "2026-07-15", "2027-07-15")]
    [InlineData("2026-07-15", RecurrenceInterval.Weekly, 31, "2026-07-15", "2026-07-22")]
    [InlineData("2026-07-15", RecurrenceInterval.Monthly, 31, "2026-07-15", "2026-08-15")]
    // the end of a short month: the series stays at the end of the month
    [InlineData("2026-02-28", RecurrenceInterval.Monthly, 31, "2026-01-31", "2026-03-31")]
    [InlineData("2026-02-28", RecurrenceInterval.Quarterly, 31, "2025-08-31", "2026-05-31")]
    [InlineData("2026-02-28", RecurrenceInterval.Quarterly, 30, "2025-11-30", "2026-05-30")]
    [InlineData("2026-06-30", RecurrenceInterval.HalfYearly, 31, "2025-12-31", "2026-12-31")]
    [InlineData("2026-02-28", RecurrenceInterval.Yearly, 29, "2024-02-29", "2027-02-28")]
    // no February has 31 days: then the day itself
    [InlineData("2026-02-28", RecurrenceInterval.Yearly, 31, "2026-02-28", "2027-02-28")]
    public void A_series_goes_on_from_its_next_date_without_drifting(string next, RecurrenceInterval interval, int day, string anchor, string after)
    {
        var from = SeriesAnchor.GoOn(Day(next), interval, day);
        Assert.Equal(Day(anchor), from);
        Assert.Equal(Day(next), Recurrence.OnOrAfter(from, interval, Day(next)));
        Assert.Equal(Day(after), Recurrence.After(from, interval, Day(next)));
    }
}
