using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Home;

namespace MatBiz.Kernel.Companies;

/// <summary>
/// The business day: today in the time zone of the company (<c>Company.TimeZone</c>), for everything the books, the numbers and the deadlines
/// of a company go by (document date, number range, validity of a price, a task that is due), wherever the one who acts sits. The time zone of
/// a person (<c>BizActor.TimeZone</c>) is only for showing a moment.
/// </summary>
public static class CompanyDay
{
    /// <summary>The day of <paramref name="utc"/> in <paramref name="timeZone"/> (an IANA name; Berlin for an unknown one).</summary>
    public static DateOnly Of(DateTimeOffset utc, string? timeZone) => DateOnly.FromDateTime(HomeClock.Local(utc, timeZone));

    /// <summary>Today in the company of the one who acts.</summary>
    public static async Task<DateOnly> TodayAsync(this ICompanyReader companies, TimeProvider clock, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(companies);
        ArgumentNullException.ThrowIfNull(clock);
        return Of(clock.GetUtcNow(), (await companies.CurrentAsync(ct)).TimeZone);
    }
}
