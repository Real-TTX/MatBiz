using System.Globalization;
using MatBiz.Domain.Tax.Reporting;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>Which periods still need a return (S-01).</summary>
public sealed class ReturnPeriodsTests
{
    /// <summary>
    /// The whole rule. Today, the length the company hands in now, the first day that counts, the periods with a return (<c>!</c>: not handed in yet), those somebody was reminded of, those it owes tax for
    /// (<c>*</c>: all, as every company but a small business) and what is due.
    /// </summary>
    [Theory]

    // months only
    [InlineData("2026-05-15", "Month", "2026-01-01", "", "", "*", "2026-01 2026-02 2026-03 2026-04")]
    [InlineData("2026-05-15", "Month", "2026-01-01", "2026-01 2026-03", "", "*", "2026-02 2026-04")] // the hole between two kept ones
    [InlineData("2026-03-15", "Month", "2025-10-01", "2025-10", "", "*", "2025-11 2025-12 2026-01 2026-02")] // over the end of a year
    [InlineData("2026-05-01", "Month", "2026-05-01", "", "", "*", "")]
    [InlineData("2026-05-31", "Month", "2026-04-01", "2026-04", "", "*", "")] // on its last day May is not over yet
    [InlineData("2026-06-01", "Month", "2026-04-01", "2026-04", "", "*", "2026-05")]

    // everything kept: only what was not handed in, of today's length or not
    [InlineData("2026-05-15", "Month", "2026-01-01", "2026-01 2026-02 2026-03 2026-04", "", "*", "")]
    [InlineData("2026-05-15", "Month", "2026-01-01", "2026-01 2026-02! 2026-03 2026-04!", "", "*", "2026-02 2026-04")]
    [InlineData("2027-01-02", "Month", "2026-01-01", "2026-Q1 2026-Q2 2026-Q3 2026-Q4!", "", "*", "2026-Q4")]

    // nothing kept yet, the module switched on in the middle of a year: from the start on, in the length of now
    [InlineData("2026-09-10", "Month", "2026-07-01", "", "", "*", "2026-07 2026-08")]
    [InlineData("2026-10-10", "Quarter", "2026-07-01", "", "", "*", "2026-Q3")]
    [InlineData("2026-10-10", "Quarter", "2026-08-01", "", "", "*", "2026-Q3")] // the period the start lies in counts
    [InlineData("2027-01-02", "Month", "2026-11-01", "", "2026-Q4", "*", "2026-11 2026-12")] // nothing says how long the last year's were: the setting

    // from quarters to months: the quarter covers its months
    [InlineData("2026-06-15", "Month", "2026-01-01", "2026-Q1", "", "*", "2026-04 2026-05")]

    // at the turn of the year the old one keeps its length, its last quarter stays one
    [InlineData("2027-01-02", "Month", "2026-01-01", "2026-Q1 2026-Q2 2026-Q3", "2026-Q4", "*", "2026-Q4")]
    [InlineData("2027-02-15", "Month", "2026-01-01", "2026-Q1 2026-Q2 2026-Q3", "", "*", "2026-Q4 2027-01")]
    [InlineData("2027-02-15", "Month", "2026-01-01", "2026-Q1 2026-Q3", "", "*", "2026-Q2 2026-Q4 2027-01")] // with a hole

    // from months to quarters: what is left of the quarter
    [InlineData("2026-07-15", "Quarter", "2026-01-01", "2026-01", "", "*", "2026-02 2026-03 2026-Q2")]
    [InlineData("2026-04-15", "Quarter", "2026-03-01", "2026-01", "", "*", "2026-03")] // not the month before the first one
    [InlineData("2027-01-02", "Quarter", "2026-01-01", "2026-01 2026-02 2026-03 2026-04 2026-05 2026-06 2026-07 2026-08 2026-09", "2026-10 2026-11 2026-12", "*", "2026-10 2026-11 2026-12")]
    [InlineData("2027-04-15", "Quarter", "2026-11-01", "2026-11", "", "*", "2026-12 2027-Q1")] // the old year in months, the new one in quarters

    // inside the running quarter: with a kept month its others are due as soon as they are over, without one it is due as a whole
    [InlineData("2027-03-05", "Quarter", "2027-01-01", "2027-01", "2027-02", "*", "2027-02")]
    [InlineData("2027-02-28", "Quarter", "2027-01-01", "2027-01", "", "*", "")]
    [InlineData("2027-04-01", "Quarter", "2027-01-01", "2027-01", "", "*", "2027-02 2027-03")]
    [InlineData("2027-03-05", "Quarter", "2026-10-01", "2026-10 2026-11 2026-12", "2027-01 2027-02", "*", "")]
    [InlineData("2027-03-05", "Quarter", "2027-01-01", "", "2027-01", "*", "")]

    // the length changed twice in a year: the newest return says how its open periods are
    [InlineData("2027-01-02", "Month", "2026-01-01", "2026-01 2026-02 2026-Q2 2026-Q3", "", "*", "2026-03 2026-Q4")]
    [InlineData("2027-01-02", "Quarter", "2026-01-01", "2026-Q1 2026-07 2026-08", "", "*", "2026-04 2026-05 2026-06 2026-09 2026-10 2026-11 2026-12")]

    // reminded of a period before the start (the module was off for a while): it stays until it is covered
    [InlineData("2026-09-10", "Month", "2026-08-01", "", "2026-05", "*", "2026-05 2026-08")]
    [InlineData("2026-09-10", "Month", "2026-05-01", "2026-05 2026-06 2026-07 2026-08", "2026-05", "*", "")]

    // the extension moves the day a return is due, not which one it is: June is open on 1 July and on 1 August
    [InlineData("2026-07-01", "Month", "2026-05-01", "2026-05!", "2026-05", "*", "2026-05 2026-06")]
    [InlineData("2026-08-01", "Month", "2026-05-01", "2026-05", "2026-06", "*", "2026-06 2026-07")]

    // a small business: only what it owes, reminded or not; a kept return stays until it is handed in
    [InlineData("2026-09-10", "Month", "2026-06-01", "", "", "", "")]
    [InlineData("2026-09-10", "Month", "2026-06-01", "", "2026-06", "2026-07", "2026-07")]
    [InlineData("2026-09-10", "Month", "2026-07-01", "2026-07!", "", "", "2026-07")]

    // it became one with the new year: November and December of the old one had tax
    [InlineData("2027-01-02", "Month", "2026-10-01", "2026-10", "2026-11 2026-12", "2026-11 2026-12", "2026-11 2026-12")]
    [InlineData("2027-02-15", "Month", "2026-10-01", "2026-10 2026-11 2026-12", "", "", "")]

    // it is none any more: the switch has no date, so everything since its oldest return is asked for (S-04)
    [InlineData("2027-02-15", "Month", "2026-11-01", "2026-11", "", "*", "2026-12 2027-01")]
    public async Task The_periods_that_are_due(string today, string kind, string start, string kept, string reminded, string owed, string due)
    {
        var asked = 0;
        var periods = await ReturnPeriods.DueAsync(
            Day(today),
            Enum.Parse<TaxPeriodKind>(kind),
            Day(start),
            [.. kept.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(k => new KeptPeriod(Read(k.TrimEnd('!')).Single(), !k.EndsWith('!')))],
            Read(reminded),
            open =>
            {
                asked++;
                Assert.DoesNotContain(open, p => kept.Split(' ').Contains(p.ToString()));
                Assert.Equal(open.Count, open.Distinct().Count());
                return Task.FromResult<IReadOnlyList<TaxPeriod>>(owed == "*" ? open : [.. open.Where(Read(owed).Contains)]);
            });

        Assert.Equal(due, string.Join(' ', periods));
        Assert.InRange(asked, 0, 1);
    }

    [Theory]
    [InlineData("2026-06-15", TaxPeriodKind.Month, 10, false, "2026-05")]
    [InlineData("2026-06-05", TaxPeriodKind.Month, 10, false, "2026-05")] // May is due on 10 June, April was on 10 May
    [InlineData("2026-06-05", TaxPeriodKind.Month, 10, true, "2026-04")] // a month more: April is due on 10 June
    [InlineData("2026-06-15", TaxPeriodKind.Month, 10, true, "2026-05")]
    [InlineData("2026-06-15", TaxPeriodKind.Quarter, 10, false, "2026-Q1")]
    [InlineData("2026-01-02", TaxPeriodKind.Month, 10, true, "2025-11")]
    public void A_company_is_not_reminded_of_what_was_due_before_it_began(string since, TaxPeriodKind kind, int dueDay, bool extension, string first) =>
        Assert.Equal(first, ReturnPeriods.First(Day(since), kind, dueDay, extension).ToString());

    private static DateOnly Day(string text) => DateOnly.Parse(text, CultureInfo.InvariantCulture);

    private static List<TaxPeriod> Read(string text) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => TaxPeriod.TryParse(t, out var period) ? period : throw new ArgumentException(t, nameof(text)))];
}
