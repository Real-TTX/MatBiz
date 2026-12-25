using System.Globalization;
using MatBiz.Domain.Tax.Reporting;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>Which periods still need a return (S-01).</summary>
public sealed class ReturnPeriodsTests
{
    [Theory]
    [InlineData("2026-01-01", "2026-04", "2026-01 2026-02 2026-03 2026-04", "")]
    [InlineData("2026-01-01", "2026-04", "2026-02 2026-04", "2026-01 2026-03")] // the hole between two kept ones
    [InlineData("2026-01-01", "2026-Q2", "2026-02 2026-03 2026-Q2", "2026-01")] // from months to quarters: what is left of the quarter
    [InlineData("2026-03-01", "2026-Q1", "2026-03", "2026-01")] // not the month before the first one
    [InlineData("2025-10-01", "2026-02", "2025-11 2025-12 2026-01 2026-02", "2025-10")] // over the end of a year
    [InlineData("2026-01-01", "2026-05", "2026-04 2026-05", "2026-Q1")] // from quarters to months: the quarter covers its months
    [InlineData("2026-05-01", "2026-04", "", "")]
    public void Every_period_without_a_return_is_open(string from, string last, string open, string kept)
    {
        var periods = ReturnPeriods.Open(DateOnly.Parse(from, CultureInfo.InvariantCulture), Read(last).Single(), Read(kept));
        Assert.Equal(open, string.Join(' ', periods));
    }

    [Theory]
    [InlineData("2026-06-15", TaxPeriodKind.Month, 10, false, "2026-05")]
    [InlineData("2026-06-05", TaxPeriodKind.Month, 10, false, "2026-05")] // May is due on 10 June, April was on 10 May
    [InlineData("2026-06-05", TaxPeriodKind.Month, 10, true, "2026-04")] // a month more: April is due on 10 June
    [InlineData("2026-06-15", TaxPeriodKind.Month, 10, true, "2026-05")]
    [InlineData("2026-06-15", TaxPeriodKind.Quarter, 10, false, "2026-Q1")]
    [InlineData("2026-01-02", TaxPeriodKind.Month, 10, true, "2025-11")]
    public void A_company_is_not_reminded_of_what_was_due_before_it_began(string since, TaxPeriodKind kind, int dueDay, bool extension, string first) =>
        Assert.Equal(first, ReturnPeriods.First(DateOnly.Parse(since, CultureInfo.InvariantCulture), kind, dueDay, extension).ToString());

    private static List<TaxPeriod> Read(string text) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => TaxPeriod.TryParse(t, out var period) ? period : throw new ArgumentException(t, nameof(text)))];
}
