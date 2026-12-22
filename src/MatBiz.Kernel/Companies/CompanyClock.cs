using MatBiz.Kernel.Data;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Companies;

/// <summary>
/// The business day: today in the time zone of the company (<c>/Company</c>, "Zeitzone"), wherever the person who acts sits. Everything a
/// company counts by the day takes it from here: the date of a document, the period of a number, the day of a price, whether a task is due.
/// The time zone of the person (<see cref="BizActor.TimeZone"/>) is only for showing a moment to them.
/// </summary>
public interface ICompanyClock
{
    /// <summary>Today in the actor's company; in <see cref="BizActor.DefaultTimeZone"/> without one.</summary>
    Task<DateOnly> TodayAsync(CancellationToken ct = default);
}

/// <summary><see cref="ICompanyClock"/> on the host's clock and <c>kernel.Company</c>.</summary>
internal sealed class CompanyClock(IBizHost host, KernelDbContext db) : ICompanyClock
{
    public async Task<DateOnly> TodayAsync(CancellationToken ct = default)
    {
        var zone = host.Actor.CompanyId is { } id
            ? await db.Set<Company>().AsNoTracking().Where(c => c.Id == id).Select(c => c.TimeZone).FirstOrDefaultAsync(ct)
            : null;
        return DayOf(host.Clock.GetUtcNow(), zone);
    }

    /// <summary>The day of <paramref name="utc"/> in <paramref name="timeZone"/>; in <see cref="BizActor.DefaultTimeZone"/> for an unknown one.</summary>
    public static DateOnly DayOf(DateTimeOffset utc, string? timeZone) => DateOnly.FromDateTime(HomeClock.Local(utc, timeZone));
}
