using System.Globalization;
using MatBiz.Domain.Service;

namespace MatBiz.Domain.Tests.Service;

/// <summary>Which state of a service order follows which, when the next maintenance is, and what hours and material come to (E-09).</summary>
public sealed class ServiceRulesTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    [Fact]
    public void Statuses_follow_the_flow()
    {
        Assert.Contains(ServiceOrderStatus.Done, ServiceRules.NextStatuses(ServiceOrderStatus.New));
        Assert.Contains(ServiceOrderStatus.InProgress, ServiceRules.NextStatuses(ServiceOrderStatus.Scheduled));
        Assert.DoesNotContain(ServiceOrderStatus.Billed, ServiceRules.NextStatuses(ServiceOrderStatus.InProgress));
        Assert.Equal([ServiceOrderStatus.InProgress], ServiceRules.NextStatuses(ServiceOrderStatus.Done));
        Assert.Empty(ServiceRules.NextStatuses(ServiceOrderStatus.Billed));
        Assert.Empty(ServiceRules.NextStatuses(ServiceOrderStatus.Cancelled));
        Assert.All(Enum.GetValues<ServiceOrderStatus>(), s =>
        {
            Assert.False(ServiceRules.CanFollow(s, ServiceOrderStatus.Billed));
            Assert.False(ServiceRules.CanFollow(s, s));
        });

        Assert.Equal(new DateOnly(2027, 2, 28), ServiceRules.NextAfter(new DateOnly(2026, 8, 31), 6));
        Assert.Null(ServiceRules.NextAfter(new DateOnly(2026, 8, 31), null));
        Assert.Null(ServiceRules.NextAfter(null, 6));
        Assert.Null(ServiceRules.NextAfter(DateOnly.MaxValue, 6));
    }

    [Theory]
    [InlineData(ServiceOrderStatus.New, true)]
    [InlineData(ServiceOrderStatus.Scheduled, true)]
    [InlineData(ServiceOrderStatus.InProgress, true)]
    [InlineData(ServiceOrderStatus.Done, false)]
    [InlineData(ServiceOrderStatus.Billed, false)]
    [InlineData(ServiceOrderStatus.Cancelled, false)]
    public void Only_an_open_order_takes_items(ServiceOrderStatus status, bool open) => Assert.Equal(open, ServiceRules.IsOpen(status));

    [Theory]
    [InlineData(null, null, 0)]
    [InlineData(null, -12, -12)]
    [InlineData(null, 0, 0)]
    [InlineData(null, 3, 0)] // booked ahead: not done yet
    [InlineData(-12, null, -12)]
    [InlineData(-12, -14, -12)] // only a quantity was corrected: the day of supply stays
    [InlineData(-12, -2, -2)] // worked once more after it was taken up again
    [InlineData(-12, 3, 0)]
    public void The_day_it_was_done_is_the_last_day_of_work_or_the_one_before(int? before, int? lastWork, int expected)
    {
        Assert.Equal(Today.AddDays(expected), ServiceRules.DoneDay(Day(before), Day(lastWork), Today));

        static DateOnly? Day(int? days) => days is { } d ? Today.AddDays(d) : null;
    }

    [Theory]
    [InlineData("", null, null)]
    [InlineData("L-9 L-5 M-2", null, -5)] // hours say it, whatever material came later
    [InlineData("M-30", -3, null)] // reserved in November, fitted in December
    [InlineData("M-30 L-3", -3, -3)]
    [InlineData("M-30 M-3 M-2", -3, -2)]
    [InlineData("M-20 M-18", null, -18)] // only material, marked done late
    public void Work_is_hours_and_without_them_material_from_the_appointment_on(string booked, int? scheduled, int? expected)
    {
        var items = booked.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(b => (b[0] == 'L' ? ServiceItemKind.Labor : ServiceItemKind.Material, Today.AddDays(int.Parse(b[1..], CultureInfo.InvariantCulture)))).ToList();
        Assert.Equal(expected is { } day ? Today.AddDays(day) : null, ServiceRules.LastWork(items, scheduled is { } s ? Today.AddDays(s) : null));
    }

    [Fact]
    public void Nothing_is_done_after_today()
    {
        Assert.True(ServiceRules.IsDoneDay(Today, Today));
        Assert.True(ServiceRules.IsDoneDay(ServiceRules.FirstDay, Today));
        Assert.False(ServiceRules.IsDoneDay(Today.AddDays(1), Today));
        Assert.False(ServiceRules.IsDoneDay(ServiceRules.FirstDay.AddDays(-1), Today));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(1, true)]
    [InlineData(120, true)]
    [InlineData(0, false)]
    [InlineData(-3, false)]
    [InlineData(121, false)]
    public void An_interval_is_1_to_120_months_or_none(int? months, bool valid) => Assert.Equal(valid, ServiceRules.IsInterval(months));

    [Theory]
    [InlineData(ServiceItemKind.Labor, "0.25", "80", null)]
    [InlineData(ServiceItemKind.Labor, "24", null, null)]
    [InlineData(ServiceItemKind.Labor, "0.1", "80", ServiceItemProblem.Hours)]
    [InlineData(ServiceItemKind.Labor, "24.25", "80", ServiceItemProblem.Hours)]
    [InlineData(ServiceItemKind.Labor, "0", "80", ServiceItemProblem.Hours)]
    [InlineData(ServiceItemKind.Material, "0.1", "0", null)]
    [InlineData(ServiceItemKind.Material, "0", "1", ServiceItemProblem.Quantity)]
    [InlineData(ServiceItemKind.Material, "-1", "1", ServiceItemProblem.Quantity)]
    [InlineData(ServiceItemKind.Material, "1.005", "1", ServiceItemProblem.Quantity)]
    [InlineData(ServiceItemKind.Material, "1000000", "1", ServiceItemProblem.Quantity)]
    [InlineData(ServiceItemKind.Material, "1", "-0.01", ServiceItemProblem.Price)]
    [InlineData(ServiceItemKind.Material, "1", "0.0125", null)]
    [InlineData(ServiceItemKind.Material, "1", "1.00005", ServiceItemProblem.Price)]
    public void Hours_come_in_quarters_and_material_in_hundredths(ServiceItemKind kind, string quantity, string? price, ServiceItemProblem? expected) =>
        Assert.Equal(expected, ServiceRules.Check(kind, Of(quantity), price is null ? null : Of(price), Today, Today));

    [Fact]
    public void A_day_nobody_can_mean_is_refused()
    {
        Assert.Null(ServiceRules.Check(ServiceItemKind.Labor, 1m, 1m, Today.AddDays(ServiceRules.DaysAhead), Today));
        Assert.Equal(ServiceItemProblem.Day, ServiceRules.Check(ServiceItemKind.Labor, 1m, 1m, Today.AddDays(ServiceRules.DaysAhead + 1), Today));
        Assert.Equal(ServiceItemProblem.Day, ServiceRules.Check(ServiceItemKind.Labor, 1m, 1m, new DateOnly(1999, 12, 31), Today));
    }

    [Fact]
    public void Every_item_is_rounded_and_a_price_nobody_knows_is_no_zero()
    {
        Assert.Equal(249.80m, ServiceRules.Amount([(2.5m, 80m), (2m, 24.90m)]));
        Assert.Equal(0.02m, ServiceRules.Amount([(0.5m, 0.01m), (0.5m, 0.01m)]));
        Assert.Equal(80m, ServiceRules.Amount([(1m, 80m), (3m, 0m)]));
        Assert.Null(ServiceRules.Amount([(1m, 80m), (3m, null)]));
        Assert.Equal(0m, ServiceRules.Amount([]));
        Assert.Equal(2.5m, ServiceRules.Hours([(ServiceItemKind.Labor, 2.5m), (ServiceItemKind.Material, 2m)]));
    }

    [Fact]
    public void What_is_due_is_told_the_days_before() => Assert.Equal((Today.AddDays(30), Today), (ServiceRules.DueUntil(Today, 30), ServiceRules.DueUntil(Today, -1)));

    private static decimal Of(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
