using MatBiz.Contracts.Home;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;

namespace MatBiz.Tests.Home;

/// <summary>The time of "Heute" (K-18) as pure functions: the days of each period, the boundaries in the company's zone, the greeting after the hour.</summary>
public sealed class HomePeriodTests
{
    static HomePeriodTests() => TextCatalog.AddSource(typeof(MatBizWeb).Assembly);

    [Theory]
    [InlineData(HomePeriod.Week, "2026-12-22", "2026-12-21", "2026-12-27")] // a Tuesday
    [InlineData(HomePeriod.Week, "2026-12-21", "2026-12-21", "2026-12-27")] // a Monday is the first day
    [InlineData(HomePeriod.Week, "2026-12-27", "2026-12-21", "2026-12-27")] // a Sunday is the last day
    [InlineData(HomePeriod.Week, "2027-01-01", "2026-12-28", "2027-01-03")] // over the turn of the year
    [InlineData(HomePeriod.Month, "2026-12-22", "2026-12-01", "2026-12-31")]
    [InlineData(HomePeriod.Month, "2028-02-10", "2028-02-01", "2028-02-29")] // a leap year
    [InlineData(HomePeriod.Quarter, "2026-12-22", "2026-10-01", "2026-12-31")]
    [InlineData(HomePeriod.Quarter, "2026-01-01", "2026-01-01", "2026-03-31")]
    [InlineData(HomePeriod.Quarter, "2026-05-31", "2026-04-01", "2026-06-30")]
    [InlineData(HomePeriod.Year, "2026-12-31", "2026-01-01", "2026-12-31")]
    public void A_period_holds_today_from_its_first_to_its_last_day(HomePeriod period, string today, string from, string to)
    {
        var (first, last) = HomeClock.Range(period, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal((DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture)), (first, last));
    }

    [Fact]
    public void The_boundaries_lie_in_the_time_zone_of_the_company()
    {
        // 31 December 2026, 23:30 UTC is already 1 January 2027 in Berlin, but not yet in New York
        var utc = new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2027, 1, 1), DateOnly.FromDateTime(HomeClock.Local(utc, "Europe/Berlin")));
        Assert.Equal(new DateOnly(2026, 12, 31), DateOnly.FromDateTime(HomeClock.Local(utc, "America/New_York")));
        Assert.Equal((new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31)), HomeClock.Range(HomePeriod.Year, DateOnly.FromDateTime(HomeClock.Local(utc, "Europe/Berlin"))));

        // the year 2027 begins in Berlin at 23:00 UTC of the day before, a summer day at 22:00 UTC
        var context = new TileContext(HomePeriod.Year, new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31), new DateOnly(2027, 1, 1)) { TimeZone = "Europe/Berlin" };
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero), context.StartUtc);
        Assert.Equal(new DateTimeOffset(2027, 12, 31, 23, 0, 0, TimeSpan.Zero), context.EndUtc);
        Assert.Equal(new DateTimeOffset(2026, 6, 14, 22, 0, 0, TimeSpan.Zero), HomeClock.StartOfDayUtc(new DateOnly(2026, 6, 15), "Europe/Berlin"));

        // an unknown zone counts as Berlin
        Assert.Equal(HomeClock.StartOfDayUtc(new DateOnly(2026, 6, 15), "Europe/Berlin"), HomeClock.StartOfDayUtc(new DateOnly(2026, 6, 15), "Nowhere/Town"));
    }

    [Theory]
    [InlineData(0, "Guten Morgen")]
    [InlineData(10, "Guten Morgen")]
    [InlineData(11, "Guten Tag")]
    [InlineData(17, "Guten Tag")]
    [InlineData(18, "Guten Abend")]
    [InlineData(23, "Guten Abend")]
    public void The_greeting_changes_at_eleven_and_at_six(int hour, string greeting)
    {
        Assert.Equal(greeting + ", Anna", HomeClock.Greeting(hour, "Anna Berger", "de"));
        Assert.Equal(greeting, HomeClock.Greeting(hour, " ", "de"));
    }

    [Fact]
    public void The_greeting_and_the_date_speak_the_language_of_the_person()
    {
        Assert.Equal("Good evening, Anna", HomeClock.Greeting(19, "Anna", "en"));
        Assert.Equal("Dienstag, 22. Dezember 2026", HomeClock.LongDate(new DateOnly(2026, 12, 22), "de"));
        Assert.Equal("Tuesday, 22 December 2026", HomeClock.LongDate(new DateOnly(2026, 12, 22), "en"));
        Assert.Equal("48.920,00 €", HomeClock.Money(48920m, "EUR", HomeClock.CultureOf("de")).Replace('\u00a0', ' '));
    }

    [Fact]
    public void A_period_is_read_from_its_name_and_every_name_has_its_text()
    {
        foreach (var period in HomePeriods.All)
        {
            Assert.Equal(period, HomePeriods.Parse(HomePeriods.NameOf(period)));
            foreach (var language in BizLanguages.Codes)
            {
                Assert.True(TextCatalog.Has("home.Period." + period, language), $"home.Period.{period} ({language})");
            }
        }

        Assert.Equal(HomePeriod.Year, HomePeriods.Parse(" YEAR "));
        Assert.Null(HomePeriods.Parse("decade"));
        Assert.Null(HomePeriods.Parse(null));
        Assert.Equal(HomePeriod.Month, HomePeriods.Default);
    }
}
