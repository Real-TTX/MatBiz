using System.Globalization;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages;

/// <summary>What is free and what is not (<c>/rental/Calendar</c>, <c>?view=month</c>, <c>?from=</c> a day in what is shown).</summary>
[RequireRight(RentalModule.Read)]
public sealed class CalendarModel(RentalUnitService units, IBizHost host) : RentalPageModel(host)
{
    private const string MonthView = "month";

    public RentalCalendar Calendar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    /// <summary>Whether there are more units than this page shows.</summary>
    public bool HasMore => Pager.Total > RentalUnitService.CalendarSize;

    /// <summary>What stands there while nothing can be rented out.</summary>
    public EmptyStateModel Empty { get; private set; } = null!;

    public DateOnly Today { get; private set; }

    /// <summary>Whether a whole month is shown, not a week.</summary>
    public bool IsMonth { get; private set; }

    /// <summary>The days that are shown, for the line under the title.</summary>
    public string Period { get; private set; } = string.Empty;

    public string Previous { get; private set; } = string.Empty;

    public string Next { get; private set; } = string.Empty;

    public string Now { get; private set; } = string.Empty;

    public string Week { get; private set; } = string.Empty;

    public string Month { get; private set; } = string.Empty;

    public Task<IActionResult> OnGetAsync(string? view, DateOnly? from, [FromQuery(Name = "page")] int? page, CancellationToken ct) => TryAsync(
        async () =>
        {
            Today = await units.TodayAsync(ct);
            IsMonth = view == MonthView;

            // an address with a day nobody rents on shows today
            var day = from is { Year: > 2000 and < 2199 } asked ? asked : Today;
            var first = IsMonth ? new DateOnly(day.Year, day.Month, 1) : day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
            var last = IsMonth ? first.AddMonths(1).AddDays(-1) : first.AddDays(6);
            var number = Math.Clamp(page ?? 1, 1, 10_000);
            var free = await units.AvailabilityAsync(first, last, null, number, ct);
            Calendar = RentalCalendar.Of(free);
            Period = IsMonth ? first.ToString("MMMM yyyy", DocumentFormat.Culture(BizLanguages.Current)) : RentalView.Span(first, last);
            (Previous, Next) = (Address(IsMonth, IsMonth ? first.AddMonths(-1) : first.AddDays(-7), number), Address(IsMonth, last.AddDays(1), number));

            // from a month with today in it the week of today is meant
            var kept = Today >= first && Today <= last ? Today : first;
            (Now, Week, Month) = (Address(IsMonth, null, number), Address(false, kept, number), Address(true, kept, number));
            Pager = new PagerModel { Page = number, PageSize = RentalUnitService.CalendarSize, Total = free.Total, Url = p => Address(IsMonth, first, p) };
            Empty = Has(RentalModule.Units)
                ? new EmptyStateModel(RentalModule.UnitIcon, Text.T("rental.Empty.Units.Title"), Text.T("rental.Empty.Units.Text"), false, RentalView.EditUnit(), Text.T("rental.Unit.New"))
                : new EmptyStateModel(RentalModule.UnitIcon, Text.T("rental.Empty.Units.Title"), Text.T("rental.Empty.Units.Text"), false, null, null);
            return Page();
        },
        BackTo(RentalModule.CalendarPage));

    /// <summary>Another day, view or page; whoever looks at the second page of the units stays there.</summary>
    private static string Address(bool month, DateOnly? day, int page) =>
        RentalModule.CalendarPage + "?view=" + (month ? MonthView : "week") + (day is { } d ? "&from=" + DocumentFormat.Iso(d) : string.Empty)
        + (page > 1 ? "&page=" + page.ToString(CultureInfo.InvariantCulture) : string.Empty);

    /// <summary>The short name of a weekday.</summary>
    public static string DayName(DateOnly day) => day.ToString("ddd", DocumentFormat.Culture(BizLanguages.Current));
}
