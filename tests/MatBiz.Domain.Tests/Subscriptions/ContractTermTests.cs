using MatBill.Domain.Billing;
using MatBiz.Domain.Subscriptions;

namespace MatBiz.Domain.Tests.Subscriptions;

/// <summary>When a contract ends that somebody cancels (E-04).</summary>
public class ContractTermTests
{
    private static DateOnly Day(string day) => DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    // a year, then a year each, three months' notice (90 days): before, on and after the last day of the notice
    [InlineData("2026-01-01", 12, 12, 90, "2026-05-01", "2026-12-31")]
    [InlineData("2026-01-01", 12, 12, 90, "2026-10-02", "2026-12-31")]
    [InlineData("2026-01-01", 12, 12, 90, "2026-10-03", "2027-12-31")]
    // in a renewal: the same around its own notice
    [InlineData("2026-01-01", 12, 12, 90, "2027-10-02", "2027-12-31")]
    [InlineData("2026-01-01", 12, 12, 90, "2027-10-03", "2028-12-31")]
    // renews by a month
    [InlineData("2026-01-01", 12, 1, 30, "2026-12-01", "2026-12-31")]
    [InlineData("2026-01-01", 12, 1, 30, "2026-12-02", "2027-01-31")]
    // cancelled before it began: the minimum term holds
    [InlineData("2026-07-01", 6, 6, 30, "2026-06-01", "2026-12-31")]
    // no notice at all: the last day of the term is enough
    [InlineData("2026-01-01", 12, 12, 0, "2026-12-31", "2026-12-31")]
    [InlineData("2026-01-01", 12, 12, 0, "2027-01-01", "2027-12-31")]
    public void With_a_renewal_it_ends_with_the_first_term_whose_notice_is_kept(string start, int minimum, int renewal, int notice, string cancelled, string end) =>
        Assert.Equal(Day(end), ContractTerm.EarliestEnd(Day(start), minimum, renewal, notice, Day(cancelled)));

    [Theory]
    // in the minimum term with the notice kept, on its last day, and too late: then the notice alone counts
    [InlineData("2026-01-01", 12, 90, "2026-05-01", "2026-12-31")]
    [InlineData("2026-01-01", 12, 90, "2026-10-02", "2026-12-31")]
    [InlineData("2026-01-01", 12, 90, "2026-10-03", "2027-01-01")]
    [InlineData("2026-01-01", 12, 30, "2027-06-15", "2027-07-15")]
    // no term at all
    [InlineData("2026-01-01", 0, 14, "2026-03-01", "2026-03-15")]
    [InlineData("2026-06-01", 0, 14, "2026-03-01", "2026-06-01")]
    public void Without_a_renewal_it_ends_after_the_notice_but_never_in_the_minimum_term(string start, int minimum, int notice, string cancelled, string end) =>
        Assert.Equal(Day(end), ContractTerm.EarliestEnd(Day(start), minimum, 0, notice, Day(cancelled)));

    [Fact]
    public void Every_end_is_counted_from_the_start()
    {
        // 31 January: a month ends on 27 February, two on 30 March, three on 29 April, and a year later on 30 January
        var start = Day("2026-01-31");
        Assert.Equal(Day("2026-02-27"), ContractTerm.EarliestEnd(start, 1, 1, 0, Day("2026-02-01")));
        Assert.Equal(Day("2026-03-30"), ContractTerm.EarliestEnd(start, 1, 1, 0, Day("2026-02-28")));
        Assert.Equal(Day("2026-04-29"), ContractTerm.EarliestEnd(start, 1, 1, 0, Day("2026-03-31")));
        Assert.Equal(Day("2027-01-30"), ContractTerm.EarliestEnd(start, 1, 1, 0, Day("2027-01-30")));
    }

    [Fact]
    public void Without_a_minimum_term_the_first_renewal_is_the_first_term() =>
        Assert.Equal(Day("2026-03-31"), ContractTerm.EarliestEnd(Day("2026-01-01"), 0, 3, 14, Day("2025-12-01")));

    [Fact]
    public void It_is_the_first_end_that_keeps_the_notice_whatever_the_terms_are()
    {
        // every combination against the definition, step by step from the start
        foreach (var start in new[] { Day("2026-01-01"), Day("2026-01-31"), Day("2028-02-29") })
        {
            foreach (var (minimum, renewal, notice) in new[] { (12, 12, 90), (24, 12, 30), (1, 1, 14), (0, 3, 28), (6, 1, 0), (3, 6, 365) })
            {
                for (var day = 0; day < 1200; day += 7)
                {
                    var cancelled = start.AddDays(day - 60);
                    var months = minimum == 0 ? renewal : minimum;
                    while (start.AddMonths(months).AddDays(-1) < cancelled.AddDays(notice))
                    {
                        months += renewal;
                    }

                    Assert.Equal(start.AddMonths(months).AddDays(-1), ContractTerm.EarliestEnd(start, minimum, renewal, notice, cancelled));
                }
            }
        }
    }

    [Fact]
    public void Terms_below_zero_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ContractTerm.EarliestEnd(Day("2026-01-01"), -1, 0, 0, Day("2026-01-01")));
        Assert.Throws<ArgumentOutOfRangeException>(() => ContractTerm.EarliestEnd(Day("2026-01-01"), 0, -1, 0, Day("2026-01-01")));
        Assert.Throws<ArgumentOutOfRangeException>(() => ContractTerm.EarliestEnd(Day("2026-01-01"), 0, 0, -1, Day("2026-01-01")));
    }

    [Theory]
    [InlineData(RecurrenceInterval.Weekly, 520)]
    [InlineData(RecurrenceInterval.Monthly, 120)]
    [InlineData(RecurrenceInterval.Quarterly, 40)]
    [InlineData(RecurrenceInterval.HalfYearly, 20)]
    [InlineData(RecurrenceInterval.Yearly, 10)]
    public void The_revenue_of_a_month_is_the_part_of_the_invoice(RecurrenceInterval interval, decimal perMonth) =>
        Assert.Equal(perMonth, RecurringRevenue.PerMonth(120m, interval));
}
