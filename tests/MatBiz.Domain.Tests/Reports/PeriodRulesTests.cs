using MatBiz.Domain.Reports;

namespace MatBiz.Domain.Tests.Reports;

/// <summary>The periods of reports (W-05): their days, what they are compared with, the points of a series and the change in per cent.</summary>
public sealed class PeriodRulesTests
{
    [Fact]
    public void A_week_runs_from_monday_to_sunday_over_the_turn_of_the_year()
    {
        var week = Span("2025-12-29", "2026-01-04");
        Assert.All(["2025-12-29", "2025-12-31", "2026-01-01", "2026-01-04"], d => Assert.Equal(week, PeriodRules.Of(PeriodKind.Week, Day(d))));
        Assert.Equal(Span("2025-12-22", "2025-12-28"), PeriodRules.Previous(week));
        Assert.Equal(Span("2024-12-30", "2025-01-05"), PeriodRules.LastYear(week));
        Assert.Equal(7, week.Days);
    }

    [Fact]
    public void Week_53_is_compared_with_the_week_52_weeks_earlier_and_no_week_counts_twice()
    {
        // 2026 has 53 weeks; week 1 of 2027 follows
        var last = PeriodRules.Of(PeriodKind.Week, Day("2026-12-31"));
        Assert.Equal(Span("2026-12-28", "2027-01-03"), last);
        Assert.Equal(Span("2025-12-29", "2026-01-04"), PeriodRules.LastYear(last));
        var next = PeriodRules.Of(PeriodKind.Week, Day("2027-01-04"));
        Assert.Equal(Span("2026-01-05", "2026-01-11"), PeriodRules.LastYear(next));

        // twelve weeks around it: the weeks a year earlier follow each other, none twice, none left out
        var weeks = PeriodRules.Buckets(new DateSpan(Day("2026-11-30"), Day("2027-02-21")), PeriodGrain.Week);
        Assert.Equal(12, weeks.Count);
        Assert.All(weeks, w => Assert.Equal(7, w.Span.Days));
        Assert.Equal(PeriodRules.LastYear(new DateSpan(Day("2026-11-30"), Day("2027-02-21"))), Joined(weeks));
    }

    [Fact]
    public void A_quarter_and_a_year_follow_the_calendar()
    {
        Assert.Equal(Span("2026-10-01", "2026-12-31"), PeriodRules.Of(PeriodKind.Quarter, Day("2026-12-24")));
        Assert.Equal(Span("2026-01-01", "2026-03-31"), PeriodRules.Of(PeriodKind.Quarter, Day("2026-01-01")));
        Assert.Equal(Span("2025-10-01", "2025-12-31"), PeriodRules.Previous(Span("2026-01-01", "2026-03-31")));
        Assert.Equal(Span("2025-01-01", "2025-03-31"), PeriodRules.LastYear(Span("2026-01-01", "2026-03-31")));
        Assert.Equal(Span("2026-01-01", "2026-12-31"), PeriodRules.Of(PeriodKind.Year, Day("2026-07-14")));
        Assert.Equal(Span("2025-01-01", "2025-12-31"), PeriodRules.Previous(Span("2026-01-01", "2026-12-31")));
        Assert.Equal((4, 1), (PeriodRules.QuarterOf(Day("2026-12-24")), PeriodRules.QuarterOf(Day("2026-03-31"))));
    }

    [Fact]
    public void A_fiscal_year_that_starts_in_july_moves_quarters_and_years()
    {
        const int July = 7;
        Assert.Equal(Span("2026-07-01", "2027-06-30"), PeriodRules.Of(PeriodKind.Year, Day("2026-12-24"), July));
        Assert.Equal(Span("2025-07-01", "2026-06-30"), PeriodRules.Of(PeriodKind.Year, Day("2026-06-30"), July));
        Assert.Equal((2026, 2025), (PeriodRules.FiscalYearOf(Day("2026-07-01"), July), PeriodRules.FiscalYearOf(Day("2026-06-30"), July)));
        Assert.Equal((1, 2, 3, 4), (PeriodRules.QuarterOf(Day("2026-07-01"), July), PeriodRules.QuarterOf(Day("2026-12-24"), July), PeriodRules.QuarterOf(Day("2027-01-02"), July), PeriodRules.QuarterOf(Day("2026-06-30"), July)));

        // from the first month on, a quarter is moved too: with February it is February to April
        Assert.Equal(Span("2026-11-01", "2027-01-31"), PeriodRules.Of(PeriodKind.Quarter, Day("2026-12-24"), 2));
        Assert.Equal(Span("2026-02-01", "2026-04-30"), PeriodRules.Of(PeriodKind.Quarter, Day("2026-04-30"), 2));

        // a month and a week do not care
        Assert.Equal(Span("2026-12-01", "2026-12-31"), PeriodRules.Of(PeriodKind.Month, Day("2026-12-24"), July));
        Assert.Throws<ArgumentOutOfRangeException>(() => PeriodRules.Of(PeriodKind.Year, Day("2026-12-24"), 13));
        Assert.Throws<ArgumentOutOfRangeException>(() => PeriodRules.Of(PeriodKind.Custom, Day("2026-12-24")));
    }

    [Fact]
    public void A_month_that_still_runs_is_compared_up_to_the_same_day()
    {
        var month = Span("2026-12-01", "2026-12-31");
        Assert.Equal(Span("2026-11-01", "2026-11-24"), PeriodRules.PreviousToDate(month, Day("2026-12-24")));
        Assert.Equal(Span("2025-12-01", "2025-12-24"), PeriodRules.LastYearToDate(month, Day("2026-12-24")));

        // on its last day and afterwards with the whole one, also when the month before is shorter
        Assert.Equal(Span("2026-11-01", "2026-11-30"), PeriodRules.PreviousToDate(month, Day("2026-12-31")));
        Assert.Equal(Span("2025-12-01", "2025-12-31"), PeriodRules.LastYearToDate(month, Day("2027-01-02")));
        Assert.Equal(Span("2026-02-01", "2026-02-28"), PeriodRules.PreviousToDate(Span("2026-03-01", "2026-03-31"), Day("2026-03-30")));
        Assert.Equal((true, false, false), (PeriodRules.Runs(month, Day("2026-12-01")), PeriodRules.Runs(month, Day("2026-12-31")), PeriodRules.Runs(month, Day("2026-11-30"))));
    }

    [Fact]
    public void A_quarter_a_year_and_a_week_that_still_run_are_compared_up_to_the_same_day()
    {
        Assert.Equal(Span("2026-07-01", "2026-09-24"), PeriodRules.PreviousToDate(Span("2026-10-01", "2026-12-31"), Day("2026-12-24")));
        Assert.Equal(Span("2025-10-01", "2025-12-24"), PeriodRules.LastYearToDate(Span("2026-10-01", "2026-12-31"), Day("2026-12-24")));
        Assert.Equal(Span("2025-01-01", "2025-12-24"), PeriodRules.PreviousToDate(Span("2026-01-01", "2026-12-31"), Day("2026-12-24")));
        Assert.Equal(Span("2026-12-14", "2026-12-17"), PeriodRules.PreviousToDate(Span("2026-12-21", "2026-12-27"), Day("2026-12-24")));
        Assert.Equal(Span("2025-12-22", "2025-12-25"), PeriodRules.LastYearToDate(Span("2026-12-21", "2026-12-27"), Day("2026-12-24")));
    }

    [Fact]
    public void A_leap_year_loses_and_doubles_no_day()
    {
        // the whole February is compared with the whole February, whatever its days
        Assert.Equal(Span("2027-02-01", "2027-02-28"), PeriodRules.LastYear(Span("2028-02-01", "2028-02-29")));
        Assert.Equal(Span("2028-02-01", "2028-02-29"), PeriodRules.LastYear(Span("2029-02-01", "2029-02-28")));
        Assert.Equal(Span("2027-01-01", "2027-02-28"), PeriodRules.LastYearToDate(Span("2028-01-01", "2028-12-31"), Day("2028-02-29")));

        // by day: 29 February has no day a year earlier; a year later the 28th carries both, so the sum stays that of the month
        var leap = PeriodRules.Buckets(Span("2028-02-01", "2028-02-29"), PeriodGrain.Day);
        Assert.Equal(29, leap.Count);
        Assert.Null(leap[^1].LastYear);
        Assert.Equal(Span("2027-02-28", "2027-02-28"), leap[^2].LastYear);
        var after = PeriodRules.Buckets(Span("2029-02-01", "2029-02-28"), PeriodGrain.Day);
        Assert.Equal(Span("2028-02-28", "2028-02-29"), after[^1].LastYear);
        Assert.Equal(Span("2028-02-28", "2028-02-29"), PeriodRules.Buckets(Span("2029-01-01", "2029-03-31"), PeriodGrain.Day)[31 + 27].LastYear);
    }

    [Fact]
    public void The_points_of_a_series_cover_the_period_and_the_year_before_without_gap_or_overlap()
    {
        // every start day over five years (two leap years and week 53 among them), several lengths, every grain, two fiscal years
        for (var day = Day("2024-01-01"); day < Day("2029-03-05"); day = day.AddDays(11))
        {
            DateSpan[] spans =
            [
                PeriodRules.Of(PeriodKind.Week, day), PeriodRules.Of(PeriodKind.Month, day), PeriodRules.Of(PeriodKind.Quarter, day, 7), PeriodRules.Of(PeriodKind.Year, day, 7),
                new(day, day), new(day, day.AddDays(24)), new(day, day.AddDays(200)), new(day, day.AddDays(365)),
            ];
            foreach (var span in spans)
            {
                foreach (var grain in Enum.GetValues<PeriodGrain>())
                {
                    foreach (var start in new[] { 1, 7, 2 })
                    {
                        var buckets = PeriodRules.Buckets(span, grain, start);
                        Assert.Equal(PeriodRules.CountOf(span, grain, start), buckets.Count);
                        Assert.Equal(span, new DateSpan(buckets[0].Span.From, buckets[^1].Span.To));
                        Assert.All(buckets.Zip(buckets.Skip(1)), p => Assert.Equal(p.First.Span.To.AddDays(1), p.Second.Span.From));
                        Assert.Equal(PeriodRules.LastYear(span), Joined(buckets));
                    }
                }
            }
        }
    }

    [Fact]
    public void A_month_and_a_quarter_are_cut_off_at_the_ends_of_the_period()
    {
        var months = PeriodRules.Buckets(Span("2026-01-15", "2026-03-10"), PeriodGrain.Month);
        Assert.Equal([Span("2026-01-15", "2026-01-31"), Span("2026-02-01", "2026-02-28"), Span("2026-03-01", "2026-03-10")], months.Select(m => m.Span));
        Assert.Equal(Span("2025-03-01", "2025-03-10"), months[^1].LastYear);
        var quarters = PeriodRules.Buckets(PeriodRules.Of(PeriodKind.Year, Day("2026-12-24"), 7), PeriodGrain.Quarter, 7);
        Assert.Equal([Span("2026-07-01", "2026-09-30"), Span("2026-10-01", "2026-12-31"), Span("2027-01-01", "2027-03-31"), Span("2027-04-01", "2027-06-30")], quarters.Select(q => q.Span));
        Assert.Throws<ArgumentOutOfRangeException>(() => PeriodRules.Buckets(Span("2020-01-01", "2026-12-31"), PeriodGrain.Day));
    }

    [Fact]
    public void Rolling_periods_move_with_the_day()
    {
        var today = Day("2026-12-24");
        Assert.Equal(Span("2026-12-01", "2026-12-31"), PeriodRules.Of(RollingPeriod.ThisMonth, today));
        Assert.Equal(Span("2026-11-01", "2026-11-30"), PeriodRules.Of(RollingPeriod.LastMonth, today));
        Assert.Equal(Span("2026-10-01", "2026-12-31"), PeriodRules.Of(RollingPeriod.ThisQuarter, today));
        Assert.Equal(Span("2026-07-01", "2026-09-30"), PeriodRules.Of(RollingPeriod.LastQuarter, today));
        Assert.Equal(Span("2026-07-01", "2027-06-30"), PeriodRules.Of(RollingPeriod.ThisYear, today, 7));
        Assert.Equal(Span("2025-07-01", "2026-06-30"), PeriodRules.Of(RollingPeriod.LastYear, today, 7));
        Assert.Equal(Span("2026-01-01", "2026-12-31"), PeriodRules.Of(RollingPeriod.Last12Months, today));
        Assert.Equal(Span("2026-02-01", "2027-01-31"), PeriodRules.Of(RollingPeriod.Last12Months, Day("2027-01-02")));
    }

    [Fact]
    public void Days_of_ones_own_go_back_by_their_length_and_by_a_year()
    {
        var own = Span("2026-03-10", "2026-03-19");
        Assert.Equal(Span("2026-02-28", "2026-03-09"), PeriodRules.Previous(own));
        Assert.Equal(Span("2025-03-10", "2025-03-19"), PeriodRules.LastYear(own));
        Assert.Equal(Span("2026-02-28", "2026-03-02"), PeriodRules.PreviousToDate(own, Day("2026-03-12")));

        // whole months stay whole months, however they were typed
        Assert.Equal(Span("2025-12-01", "2026-02-28"), PeriodRules.Previous(Span("2026-03-01", "2026-05-31")));
    }

    [Theory]
    [InlineData("2026-01-01", "2026-03-31", "2026-04-01", "2026-06-30")]
    [InlineData("2025-12-01", "2026-02-28", "2026-03-01", "2026-05-31")]
    [InlineData("2026-02-01", "2026-02-28", "2026-03-01", "2026-03-31")]
    [InlineData("2026-03-10", "2026-03-19", "2026-03-20", "2026-03-29")]
    [InlineData("2026-12-28", "2027-01-03", "2027-01-04", "2027-01-10")]
    public void The_next_period_is_the_other_way_of_the_previous_one(string from, string to, string nextFrom, string nextTo)
    {
        Assert.Equal(Span(nextFrom, nextTo), PeriodRules.Next(Span(from, to)));
        Assert.Equal(Span(from, to), PeriodRules.Previous(Span(nextFrom, nextTo)));
    }

    [Fact]
    public void A_period_that_runs_is_compared_with_its_days_up_to_today()
    {
        var june = Span("2026-06-01", "2026-06-30");
        Assert.Equal(Span("2026-06-01", "2026-06-15"), PeriodRules.ToDate(june, Day("2026-06-15")));
        Assert.Equal(june, PeriodRules.ToDate(june, Day("2026-06-30")));
        Assert.Equal(june, PeriodRules.ToDate(june, Day("2026-07-01")));
        Assert.Equal(june, PeriodRules.ToDate(june, Day("2026-05-31")));
    }

    [Fact]
    public void Nothing_grows_from_nothing()
    {
        Assert.Equal(0.124m, PeriodRules.Change(48_920m, 43_523.13m));
        Assert.Equal(-1m, PeriodRules.Change(0m, 100m));
        Assert.Equal(-1.5m, PeriodRules.Change(-50m, 100m));
        Assert.Null(PeriodRules.Change(100m, 0m));
        Assert.Null(PeriodRules.Change(100m, -20m));
        Assert.Null(PeriodRules.Change(100m, null));
        Assert.Equal(0.8m, PeriodRules.Share(4000m, 5000m));
        Assert.Null(PeriodRules.Share(10m, 0m));
        Assert.Null(PeriodRules.Share(10m, -5m));
    }

    [Fact]
    public void A_week_day_by_day_stands_beside_the_same_weekdays_a_year_earlier()
    {
        // a Tuesday beside a Tuesday, also in week 53 and where the span begins right before a month
        var days = PeriodRules.Buckets(PeriodRules.Of(PeriodKind.Week, Day("2020-12-30")), PeriodGrain.Day);
        Assert.All(days, d => Assert.Equal(new DateSpan(d.Span.From.AddDays(-364), d.Span.From.AddDays(-364)), d.LastYear));
        var months = PeriodRules.Buckets(PeriodRules.Of(PeriodKind.Week, Day("2024-10-01")), PeriodGrain.Month);
        Assert.Equal([null, new DateSpan(Day("2023-10-02"), Day("2023-10-08"))], months.Select(m => m.LastYear));
    }

    private static DateSpan Joined(IReadOnlyList<PeriodBucket> buckets)
    {
        var earlier = buckets.Where(b => b.LastYear is not null).Select(b => b.LastYear!.Value).ToList();
        Assert.All(earlier.Zip(earlier.Skip(1)), p => Assert.Equal(p.First.To.AddDays(1), p.Second.From));
        return new DateSpan(earlier[0].From, earlier[^1].To);
    }

    private static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static DateSpan Span(string from, string to) => new(Day(from), Day(to));
}
