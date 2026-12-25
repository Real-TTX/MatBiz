using MatBiz.Domain.Projects;

namespace MatBiz.Domain.Tests.Projects;

/// <summary>What a stopwatch counted, on the days it belongs to: across midnight, and when the clock changes (E-05).</summary>
public sealed class TimerRulesTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    [Theory]
    [InlineData(0, "0.25")] // a click is a quarter
    [InlineData(1, "0.25")]
    [InlineData(22, "0.25")]
    [InlineData(23, "0.5")] // 22.5 minutes are the border
    [InlineData(52, "0.75")]
    [InlineData(53, "1")]
    [InlineData(480, "8")]
    public void Time_is_rounded_to_the_nearest_quarter(int minutes, string hours)
    {
        var start = At(2026, 6, 15, 9, 0);
        Assert.Equal([(new DateOnly(2026, 6, 15), Of(hours))], TimerRules.Split(start, start.AddMinutes(minutes), Berlin));
    }

    [Fact]
    public void Across_midnight_each_day_gets_its_part_and_the_sum_is_that_of_the_whole()
    {
        // 22:40 to 01:20: 80 and 80 minutes, 160 together are 2.75 h
        var days = TimerRules.Split(At(2026, 6, 15, 22, 40), At(2026, 6, 16, 1, 20), Berlin);
        Assert.Equal([(new DateOnly(2026, 6, 15), 1.25m), (new DateOnly(2026, 6, 16), 1.5m)], days);

        // a few minutes on the other side are no entry of their own
        Assert.Equal([(new DateOnly(2026, 6, 15), 1m)], TimerRules.Split(At(2026, 6, 15, 23, 0), At(2026, 6, 16, 0, 5), Berlin));
        Assert.Equal([(new DateOnly(2026, 6, 16), 1m)], TimerRules.Split(At(2026, 6, 15, 23, 55), At(2026, 6, 16, 0, 55), Berlin));

        // until midnight exactly is one day
        Assert.Equal([(new DateOnly(2026, 6, 15), 2m)], TimerRules.Split(At(2026, 6, 15, 22, 0), At(2026, 6, 16, 0, 0), Berlin));
    }

    [Fact]
    public void The_hour_that_is_left_out_in_spring_is_not_counted()
    {
        // 29 March 2026: 02:00 becomes 03:00. 23:00 to 06:00 on the clock are six hours
        var days = TimerRules.Split(At(2026, 3, 28, 23, 0), At(2026, 3, 29, 6, 0), Berlin);
        Assert.Equal([(new DateOnly(2026, 3, 28), 1m), (new DateOnly(2026, 3, 29), 5m)], days);
    }

    [Fact]
    public void The_hour_that_comes_twice_in_autumn_counts_twice()
    {
        // 25 October 2026: 03:00 becomes 02:00. 23:00 to 06:00 on the clock are eight hours
        var days = TimerRules.Split(At(2026, 10, 24, 23, 0), At(2026, 10, 25, 6, 0), Berlin);
        Assert.Equal([(new DateOnly(2026, 10, 24), 1m), (new DateOnly(2026, 10, 25), 7m)], days);

        // within the hour itself: 02:30 in summer time to 02:30 in winter time
        var start = new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero);
        Assert.Equal([(new DateOnly(2026, 10, 25), 1m)], TimerRules.Split(start, start.AddHours(1), Berlin));
    }

    [Fact]
    public void A_day_that_starts_at_one_o_clock_is_a_day()
    {
        // in Beirut the clock goes from 00:00 to 01:00
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Beirut");
        var start = new DateTimeOffset(2026, 3, 28, 21, 0, 0, TimeSpan.Zero); // 23:00
        Assert.Equal([(new DateOnly(2026, 3, 28), 1m), (new DateOnly(2026, 3, 29), 2m)], TimerRules.Split(start, start.AddHours(3), zone));
    }

    [Fact]
    public void After_16_hours_it_was_forgotten()
    {
        var start = At(2026, 6, 15, 6, 0);
        Assert.False(TimerRules.IsForgotten(start, start.AddHours(16)));
        Assert.True(TimerRules.IsForgotten(start, start.AddHours(16).AddSeconds(1)));
    }

    /// <summary>A moment on the clock of Berlin.</summary>
    private static DateTimeOffset At(int year, int month, int day, int hour, int minute)
    {
        var local = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Berlin.GetUtcOffset(local));
    }

    private static decimal Of(string number) => decimal.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
}
