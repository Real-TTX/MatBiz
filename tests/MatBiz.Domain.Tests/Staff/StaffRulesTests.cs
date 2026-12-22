using MatBiz.Domain.Staff;

namespace MatBiz.Domain.Tests.Staff;

/// <summary>The pure rules of the staff module (E-13), from generation 2's <c>HrTests.Working_days_and_the_legal_break</c>.</summary>
public sealed class StaffRulesTests
{
    [Fact]
    public void Working_days_and_the_default_break()
    {
        // generation 2: Monday to Friday, the break by the hours, 7.5 hours from 8 to 16 with half an hour off
        Assert.Equal(5, StaffRules.WorkingDays(new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 18)));
        Assert.Equal(0, StaffRules.WorkingDays(new DateOnly(2026, 10, 17), new DateOnly(2026, 10, 18)));
        Assert.Equal(0, StaffRules.DefaultBreak(6 * 60));
        Assert.Equal(30, StaffRules.DefaultBreak((6 * 60) + 1));
        Assert.Equal(45, StaffRules.DefaultBreak((9 * 60) + 1));
        Assert.Equal(7.5m, StaffRules.Hours(new TimeOnly(8, 0), new TimeOnly(16, 0), 30));

        // new: a holiday of the company is no working day, and a week of four days
        var holiday = new[] { new DateOnly(2026, 10, 14) };
        Assert.Equal(4, StaffRules.WorkingDays(new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 18), holidays: holiday));
        var fourDays = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday };
        Assert.Equal(4, StaffRules.WorkingDays(new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 18), fourDays));
        Assert.Equal(3, StaffRules.WorkingDays(new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 18), fourDays, holiday));
        Assert.Equal(0, StaffRules.WorkingDays(new DateOnly(2026, 10, 16), new DateOnly(2026, 10, 18), fourDays));
    }

    [Fact]
    public void Hours_are_never_negative()
    {
        Assert.Equal(0m, StaffRules.Hours(new TimeOnly(8, 0), new TimeOnly(8, 20), 30));
        Assert.Equal(0m, StaffRules.Hours(new TimeOnly(9, 0), new TimeOnly(8, 0), 0));
        Assert.Equal(0.33m, StaffRules.Hours(new TimeOnly(8, 0), new TimeOnly(8, 20), 0));
    }

    [Fact]
    public void The_hours_that_passed_when_the_clocks_are_changed()
    {
        // October: an hour comes twice; March: an hour is missing
        Assert.Equal(6m, StaffRules.Hours(new TimeOnly(1, 0), new TimeOnly(6, 0), 0, 60));
        Assert.Equal(0.33m, StaffRules.Hours(new TimeOnly(2, 50), new TimeOnly(2, 10), 0, 60));
        Assert.Equal(3.5m, StaffRules.Hours(new TimeOnly(1, 0), new TimeOnly(6, 0), 30, -60));
        Assert.Equal(0, StaffRules.Minutes(new TimeOnly(9, 0), new TimeOnly(8, 0)));
    }

    [Fact]
    public void Working_days_reach_the_last_day_of_the_calendar() =>
        Assert.Equal(1, StaffRules.WorkingDays(DateOnly.MaxValue, DateOnly.MaxValue));

    [Fact]
    public void A_holiday_entered_after_an_absence_does_not_lower_the_target_twice()
    {
        var monday = new DateOnly(2026, 11, 2);
        AbsenceSpan[] vacation = [new(AbsenceKind.Vacation, AbsenceStatus.Approved, monday, monday.AddDays(4), 5)];

        // fifteen working days, one of them a holiday, four of the others vacation: ten days of eight hours
        Assert.Equal(80m, Target(StaffRules.DefaultWorkdays, [new DateOnly(2026, 11, 5)]));

        // from now on Monday to Thursday, ten hours a day: twelve working days, four of them vacation
        Assert.Equal(80m, Target([DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday], []));

        decimal Target(IReadOnlyList<DayOfWeek> workdays, DateOnly[] holidays) =>
            StaffRules.YearSummary(2026, new DateOnly(2026, 11, 20), 30, 40m, workdays, monday, null, holidays, vacation, 0).TargetHours;
    }

    [Fact]
    public void The_weekly_pattern_reads_and_writes_as_text()
    {
        Assert.True(StaffRules.TryParseWorkdays("fri, mon,Tue", out var days));
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Friday], days);
        Assert.Equal("Mon,Tue,Fri", StaffRules.FormatWorkdays(days));
        Assert.False(StaffRules.TryParseWorkdays("Mon,Funday", out _));
        Assert.False(StaffRules.TryParseWorkdays(" ", out _));
        Assert.Equal(StaffRules.DefaultWorkdays, StaffRules.ParseWorkdays(null));
        Assert.Equal(StaffRules.DefaultWorkdaysText, StaffRules.FormatWorkdays(StaffRules.DefaultWorkdays));
    }

    [Fact]
    public void The_year_counts_vacation_sickness_and_hours()
    {
        var monday = new DateOnly(2026, 11, 2);
        var absences = new[]
        {
            new AbsenceSpan(AbsenceKind.Vacation, AbsenceStatus.Approved, monday, monday.AddDays(2), 3),
            new AbsenceSpan(AbsenceKind.Vacation, AbsenceStatus.Requested, monday.AddDays(7), monday.AddDays(8), 2),
            new AbsenceSpan(AbsenceKind.Vacation, AbsenceStatus.Rejected, monday.AddDays(9), monday.AddDays(9), 1),
            new AbsenceSpan(AbsenceKind.Sick, AbsenceStatus.Approved, monday.AddDays(14), monday.AddDays(15), 2),

            // across the turn of the year: two of its days lie in 2026 (Thursday 31.12. and Wednesday 30.12.)
            new AbsenceSpan(AbsenceKind.Vacation, AbsenceStatus.Approved, new DateOnly(2026, 12, 30), new DateOnly(2027, 1, 5), 5),
        };

        // entry on Monday 2.11., today Friday 20.11.: 15 working days, 3 vacation and 2 sick leave approved, 8 hours a day
        var year = StaffRules.YearSummary(2026, new DateOnly(2026, 11, 20), 30, 40m, StaffRules.DefaultWorkdays, monday, null, [], absences, 70.5m);

        Assert.Equal((30, 5m, 2m, 2m), (year.Entitlement, year.VacationTaken, year.VacationRequested, year.SickDays));
        Assert.Equal(23m, year.VacationLeft);
        Assert.Equal(80m, year.TargetHours);
        Assert.Equal((70.5m, -9.5m), (year.WorkedHours, year.Balance));

        // the exit ends the target; a year that has not begun owes nothing
        Assert.Equal(16m, StaffRules.YearSummary(2026, new DateOnly(2026, 11, 20), 30, 40m, StaffRules.DefaultWorkdays, monday, monday.AddDays(1), [], [], 0).TargetHours);
        Assert.Equal(0m, StaffRules.YearSummary(2027, new DateOnly(2026, 11, 20), 30, 40m, StaffRules.DefaultWorkdays, null, null, [], [], 0).TargetHours);
    }
}
