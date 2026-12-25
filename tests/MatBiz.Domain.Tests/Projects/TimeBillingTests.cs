using MatBiz.Domain.Projects;

namespace MatBiz.Domain.Tests.Projects;

/// <summary>How hours become lines of an invoice (E-05).</summary>
public sealed class TimeBillingTests
{
    private static readonly DateOnly Monday = new(2026, 6, 15);

    private static readonly BillableTime[] Times =
    [
        new(2, "Berta", Monday.AddDays(1), 1.25m, "Kabel"),
        new(1, "Anna", Monday, 2.5m, "Plan"),
        new(2, "Berta", Monday, 0.75m, null),
        new(3, "Anna", Monday.AddDays(3), 1m, "Test"),
    ];

    [Fact]
    public void One_line_for_everything()
    {
        var line = Assert.Single(TimeBilling.Lines(Times, TimeGrouping.Total, 90m));
        Assert.Equal((5.5m, 90m, 495m), (line.Hours, line.UnitPrice, line.Amount));
        Assert.Equal((null, null, null), (line.PersonName, line.Day, line.Description));
    }

    [Fact]
    public void One_line_per_person_also_when_two_have_the_same_name()
    {
        var lines = TimeBilling.Lines(Times, TimeGrouping.PerPerson, 90m);
        Assert.Equal([("Anna", 2.5m), ("Anna", 1m), ("Berta", 2m)], lines.Select(l => (l.PersonName!, l.Hours)));
        Assert.Equal(495m, lines.Sum(l => l.Amount));
    }

    [Fact]
    public void One_line_per_entry_in_the_order_of_the_days()
    {
        var lines = TimeBilling.Lines(Times, TimeGrouping.PerEntry, 90m);
        Assert.Equal([(Monday, "Plan"), (Monday, null), (Monday.AddDays(1), "Kabel"), (Monday.AddDays(3), "Test")], lines.Select(l => (l.Day!.Value, l.Description)));
        Assert.All(lines, l => Assert.Null(l.PersonName));
    }

    [Theory]
    [InlineData(TimeGrouping.Total)]
    [InlineData(TimeGrouping.PerPerson)]
    [InlineData(TimeGrouping.PerEntry)]
    public void Every_grouping_has_every_hour_once(TimeGrouping grouping) => Assert.Equal(5.5m, TimeBilling.Lines(Times, grouping, 90m).Sum(l => l.Hours));

    [Fact]
    public void Each_line_is_rounded_by_itself_as_the_invoice_does_it()
    {
        // 0.25 h at 33.33 is 8.3325
        BillableTime[] times = [.. Enumerable.Range(0, 3).Select(i => new BillableTime(1, "Anna", Monday.AddDays(i), 0.25m, null))];
        Assert.Equal(25m, TimeBilling.Lines(times, TimeGrouping.Total, 33.33m).Sum(l => l.Amount));
        Assert.Equal(24.99m, TimeBilling.Lines(times, TimeGrouping.PerEntry, 33.33m).Sum(l => l.Amount));
    }

    [Fact]
    public void Nothing_makes_nothing()
    {
        Assert.Empty(TimeBilling.Lines([], TimeGrouping.Total, 90m));
        Assert.Null(TimeBilling.Period([]));
        Assert.Equal((Monday, Monday.AddDays(3)), TimeBilling.Period(Times));
    }
}
