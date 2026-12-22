using System.Globalization;
using MatBiz.Contracts.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Home;

/// <summary>The time of "Heute" as pure functions (K-18): the days of a period, today in a time zone, the greeting after the hour, cultures and amounts.</summary>
public static class HomeClock
{
    /// <summary>Until this hour (exclusive) the greeting is "Guten Morgen".</summary>
    public const int MorningEnds = 11;

    /// <summary>Until this hour (exclusive) the greeting is "Guten Tag"; then "Guten Abend".</summary>
    public const int DayEnds = 18;

    /// <summary>The first and the last day of the <paramref name="period"/> that holds <paramref name="today"/>: a week runs Monday to Sunday.</summary>
    public static (DateOnly From, DateOnly To) Range(HomePeriod period, DateOnly today)
    {
        switch (period)
        {
            case HomePeriod.Week:
                var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
                return (monday, monday.AddDays(6));
            case HomePeriod.Quarter:
                var first = new DateOnly(today.Year, ((today.Month - 1) / 3 * 3) + 1, 1);
                return (first, first.AddMonths(3).AddDays(-1));
            case HomePeriod.Year:
                return (new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31));
            default:
                var start = new DateOnly(today.Year, today.Month, 1);
                return (start, start.AddMonths(1).AddDays(-1));
        }
    }

    /// <summary>The zone of an IANA name; Berlin for an unknown one.</summary>
    public static TimeZoneInfo Zone(string? timeZone) =>
        timeZone is { Length: > 0 } && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var zone)
            ? zone
            : TimeZoneInfo.FindSystemTimeZoneById(BizActor.DefaultTimeZone);

    /// <summary>The local time of <paramref name="utc"/> in <paramref name="timeZone"/>.</summary>
    public static DateTime Local(DateTimeOffset utc, string? timeZone) => TimeZoneInfo.ConvertTime(utc, Zone(timeZone)).DateTime;

    /// <summary>The moment (UTC) <paramref name="day"/> begins in <paramref name="timeZone"/>.</summary>
    public static DateTimeOffset StartOfDayUtc(DateOnly day, string? timeZone)
    {
        var zone = Zone(timeZone);
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        // a day that begins in a gap of the clock (rare) begins an hour later
        while (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    /// <summary>The text key of the greeting at <paramref name="hour"/> (0 to 23): morning before 11, day before 18, then evening.</summary>
    public static string GreetingKey(int hour) => hour switch
    {
        < MorningEnds => "home.Greeting.Morning",
        < DayEnds => "home.Greeting.Day",
        _ => "home.Greeting.Evening",
    };

    /// <summary>The greeting at <paramref name="hour"/> in <paramref name="language"/>, with the first name of <paramref name="displayName"/> when there is one.</summary>
    public static string Greeting(int hour, string? displayName, string language)
    {
        var greeting = Text.In(language, GreetingKey(hour));
        var first = displayName?.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrEmpty(first) ? greeting : Text.In(language, "home.Greeting.WithName", greeting, first);
    }

    /// <summary>The culture of a language of MatBiz: <c>de-DE</c> or <c>en-GB</c>.</summary>
    public static CultureInfo CultureOf(string? language) =>
        CultureInfo.GetCultureInfo(BizLanguages.Normalize(language) == "en" ? "en-GB" : "de-DE");

    /// <summary>Today written out in <paramref name="language"/> (<c>Dienstag, 22. Dezember 2026</c>).</summary>
    public static string LongDate(DateOnly day, string? language) => day.ToString("D", CultureOf(language));

    /// <summary>An amount in <paramref name="currency"/> as <paramref name="culture"/> writes money (<c>48.920,00 €</c>).</summary>
    public static string Money(decimal amount, string? currency, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var format = (NumberFormatInfo)culture.NumberFormat.Clone();
        format.CurrencySymbol = (currency ?? string.Empty).ToUpperInvariant() switch
        {
            "" or "EUR" => "€",
            "USD" => "$",
            "GBP" => "£",
            var code => code,
        };
        return amount.ToString("C2", format);
    }
}
