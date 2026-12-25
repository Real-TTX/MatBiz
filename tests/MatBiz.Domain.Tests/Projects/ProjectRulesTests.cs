using MatBiz.Domain.Projects;

namespace MatBiz.Domain.Tests.Projects;

/// <summary>What hours a day takes, what they are worth and when a budget warns (E-05).</summary>
public sealed class ProjectRulesTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    [Theory]
    [InlineData(ProjectStatus.Planned, true)]
    [InlineData(ProjectStatus.Active, true)]
    [InlineData(ProjectStatus.OnHold, false)]
    [InlineData(ProjectStatus.Completed, false)]
    [InlineData(ProjectStatus.Cancelled, false)]
    public void Only_a_planned_or_running_project_takes_hours(ProjectStatus status, bool takes) => Assert.Equal(takes, ProjectRules.TakesHours(status));

    [Theory]
    [InlineData("0.25", "0", null)]
    [InlineData("24", "0", null)]
    [InlineData("7.75", "16.25", null)]
    [InlineData("0", "0", TimeProblem.Hours)]
    [InlineData("-1", "0", TimeProblem.Hours)]
    [InlineData("0.1", "0", TimeProblem.Hours)]
    [InlineData("1.3", "0", TimeProblem.Hours)]
    [InlineData("24.25", "0", TimeProblem.Hours)]
    [InlineData("8", "16.25", TimeProblem.DayFull)]
    public void A_day_takes_quarter_hours_up_to_24(string hours, string others, TimeProblem? expected) =>
        Assert.Equal(expected, ProjectRules.Check(Of(hours), Today, Today, Of(others)));

    [Fact]
    public void Hours_are_booked_a_week_ahead_at_most_and_never_before_2000()
    {
        Assert.Null(ProjectRules.Check(1m, Today.AddDays(7), Today, 0m));
        Assert.Equal(TimeProblem.TooFarAhead, ProjectRules.Check(1m, Today.AddDays(8), Today, 0m));
        Assert.Null(ProjectRules.Check(1m, new DateOnly(2000, 1, 1), Today, 0m));
        Assert.Equal(TimeProblem.TooLongAgo, ProjectRules.Check(1m, new DateOnly(1999, 12, 31), Today, 0m));
    }

    [Fact]
    public void The_value_is_rounded_once_and_nothing_without_a_rate()
    {
        Assert.Equal(540m, ProjectRules.Value(6m, 90m));
        Assert.Equal(25.03m, ProjectRules.Value(0.25m, 100.10m)); // 25.025
        Assert.Null(ProjectRules.Value(6m, null));
    }

    [Fact]
    public void The_used_part_of_a_budget_is_cut_off_so_that_only_all_of_it_is_100()
    {
        Assert.Equal(85, ProjectRules.UsedPercent(8.5m, 10m));
        Assert.Equal(99, ProjectRules.UsedPercent(999.75m, 1000m));
        Assert.Equal(100, ProjectRules.UsedPercent(1000m, 1000m));
        Assert.Equal(120, ProjectRules.UsedPercent(12m, 10m));
        Assert.Null(ProjectRules.UsedPercent(5m, null));
        Assert.Null(ProjectRules.UsedPercent(5m, 0m));
        Assert.Null(ProjectRules.UsedPercent(null, 100m));
        Assert.Equal(int.MaxValue, ProjectRules.UsedPercent(99_999_999m, 0.01m));
        Assert.False(ProjectRules.IsOver(10m, 10m));
        Assert.True(ProjectRules.IsOver(10.25m, 10m));
        Assert.False(ProjectRules.IsOver(10m, null));
    }

    [Theory]
    [InlineData(79, null, 80, null, false)]
    [InlineData(80, null, 80, null, true)]
    [InlineData(null, 80, 80, null, true)]
    [InlineData(10, 95, 80, null, true)]
    [InlineData(95, null, 80, 80, false)] // told already
    [InlineData(95, null, 90, 80, true)] // the threshold went up: told once more
    [InlineData(95, null, 70, 80, false)] // and down: not again
    [InlineData(200, 200, 0, null, false)] // never
    public void A_budget_warns_once_at_its_threshold(int? hours, int? amount, int threshold, int? told, bool warns) => Assert.Equal(warns, ProjectRules.Warns(hours, amount, threshold, told));

    private static decimal Of(string number) => decimal.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
}
