using System.Globalization;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Areas.Staff;

/// <summary>
/// The addresses of the pages of the module "Personal" and how they write days, times and hours: in the language of the page (the culture of the
/// thread is invariant on purpose, only the language changes with the request).
/// </summary>
public static class StaffPaths
{
    /// <summary>"Meine Zeit".</summary>
    public const string MyTime = "/staff";

    /// <summary>The list of employees.</summary>
    public const string Employees = "/staff/Employees";

    /// <summary>The absences.</summary>
    public const string Absences = "/staff/Absences";

    /// <summary>The holidays.</summary>
    public const string Holidays = "/staff/Holidays";

    /// <summary>The page of an employee, on a tab.</summary>
    public static string Details(Guid id, string? tab = null) =>
        "/staff/Employees/Details?id=" + id.ToString("D") + (string.IsNullOrEmpty(tab) ? string.Empty : "&tab=" + Uri.EscapeDataString(tab));

    /// <summary>The form of an employee (a new one without <paramref name="id"/>).</summary>
    public static string EditEmployee(Guid? id = null) => "/staff/Employees/Edit" + (id is { } given ? "?id=" + given.ToString("D") : string.Empty);

    /// <summary>The page of an absence (a new request without <paramref name="id"/>).</summary>
    public static string Absence(Guid? id = null) => "/staff/Absences/Edit" + (id is { } given ? "?id=" + given.ToString("D") : string.Empty);

    /// <summary>A day as the language of the page writes it (<c>02.11.2026</c>, <c>02/11/2026</c>).</summary>
    public static string Day(DateOnly? day) => day?.ToString("d", Culture) ?? string.Empty;

    /// <summary>A day with its weekday (<c>Mo, 02.11.2026</c>).</summary>
    public static string DayLong(DateOnly day) => day.ToString("ddd", Culture) + ", " + Day(day);

    /// <summary>A month with its year (<c>November 2026</c>).</summary>
    public static string Month(DateOnly day) => day.ToString("MMMM yyyy", Culture);

    /// <summary>A span of days (<c>02.11.2026 – 04.11.2026</c>, one day alone).</summary>
    public static string Span(DateOnly from, DateOnly to) => from == to ? Day(from) : Day(from) + " \u2013 " + Day(to);

    /// <summary>A time of day (<c>08:00</c>).</summary>
    public static string Time(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Hours with two decimals (<c>7,50</c>), a sign when asked for.</summary>
    public static string Hours(decimal hours, bool sign = false) =>
        (sign && hours > 0 ? "+" : string.Empty) + hours.ToString("N2", Culture);

    /// <summary>Days with at most one decimal (<c>3</c>, <c>2,5</c>).</summary>
    public static string Days(decimal days) => days.ToString("0.#", Culture);

    /// <summary>The value of a date field (<c>yyyy-MM-dd</c>).</summary>
    public static string DateValue(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>The value of a time field (<c>HH:mm</c>).</summary>
    public static string TimeValue(TimeOnly? time) => Time(time);

    /// <summary>The culture of the language of the page: <c>de-DE</c> or <c>en-GB</c>.</summary>
    private static CultureInfo Culture => HomeClock.CultureOf(BizLanguages.Current);

    /// <summary>The key of the text of a kind.</summary>
    public static string KindKey(AbsenceKind? kind) => kind is { } k ? "staff.Kind." + k : "staff.Kind.Hidden";

    /// <summary>The key of the text of a status.</summary>
    public static string StatusKey(AbsenceStatus status) => "staff.Status." + status;

    /// <summary>The tone of the pill of a status.</summary>
    public static string StatusTone(AbsenceStatus status) => status switch
    {
        AbsenceStatus.Requested => "mat-pill--warn",
        AbsenceStatus.Approved => "mat-pill--ok",
        _ => "mat-pill--plain",
    };

    /// <summary>The days of a week in order, Monday first, with their key in the text catalogue.</summary>
    public static IReadOnlyList<(DayOfWeek Day, string Name, string Key)> Week { get; } =
        [.. new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday }
            .Select(d => (d, StaffRules.NameOf(d), "staff.Day." + StaffRules.NameOf(d)))];
}
