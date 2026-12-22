using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Contracts;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Web.Lists;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Staff.Pages.Absences;

/// <summary>
/// The absences of the company (<c>/staff/Absences</c>) for those who read the staff (<see cref="StaffModule.Read"/>) or decide requests
/// (<see cref="StaffModule.Approve"/>), on three views: <c>requests</c> (the open requests with "Genehmigen" and "Ablehnen", and every absence as a list
/// with filters, K-12), <c>calendar</c> (the absences and holidays of a month, <c>?month=yyyy-MM</c>, drawn by MatUi's schedule) and <c>year</c> (the
/// figures of every employee, <c>?year=</c>). The calendar and the year need <see cref="StaffModule.Read"/>.
/// </summary>
public sealed class IndexModel(AbsenceService absences, HolidayService holidays, EmployeeService employees, SavedViewService views, IBizHost host) : UiPageModel
{
    /// <summary>The most days one request for entries of the calendar covers: more than the six weeks of a month.</summary>
    private const int MostDays = 62;

    /// <summary>How the entries of the calendar are written for MatUi's schedule.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The view: <c>requests</c>, <c>calendar</c> or <c>year</c>.</summary>
    [BindProperty(SupportsGet = true)]
    public string? View { get; set; }

    /// <summary>The month of the calendar (<c>yyyy-MM</c>).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Month { get; set; }

    /// <summary>The year of the figures.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Year { get; set; }

    /// <summary>The list of absences.</summary>
    public ListPage<AbsenceDto>? List { get; private set; }

    /// <summary>The requests that wait for a decision.</summary>
    public IReadOnlyList<AbsenceDto> Open { get; private set; } = [];

    /// <summary>The day the calendar opens on: today in its month, else the first of the month asked for.</summary>
    public DateOnly Day { get; private set; }

    /// <summary>The first day of the calendar: the Monday of the week the month begins in.</summary>
    public DateOnly From { get; private set; }

    /// <summary>The last day of the calendar: the Sunday of the week the month ends in.</summary>
    public DateOnly To { get; private set; }

    /// <summary>The absences and holidays from <see cref="From"/> to <see cref="To"/>.</summary>
    public IReadOnlyList<CalendarEntry> Entries { get; private set; } = [];

    /// <summary>The figures of the year.</summary>
    public IReadOnlyList<YearSummaryDto> Years { get; private set; } = [];

    /// <summary>The year of the figures.</summary>
    public int ShownYear { get; private set; }

    /// <summary>The view shown.</summary>
    public string Shown => View is "calendar" or "year" && CanRead ? View : "requests";

    /// <summary>Whether the one who acts reads the staff.</summary>
    public bool CanRead => host.Actor.Has(StaffModule.Read);

    /// <summary>Whether the one who acts decides requests.</summary>
    public bool CanApprove => host.Actor.Has(StaffModule.Approve);

    /// <summary>Whether the one who acts may enter absences of others.</summary>
    public bool CanManage => host.Actor.Has(StaffModule.Manage);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!CanRead && !CanApprove)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var today = await employees.TodayAsync(ct);
        switch (Shown)
        {
            case "calendar":
                var first = DateOnly.TryParseExact(Month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) && month.Year is >= 2000 and <= 2100
                    ? month
                    : new DateOnly(today.Year, today.Month, 1);
                var last = first.AddMonths(1).AddDays(-1);
                Day = today >= first && today <= last ? today : first;
                From = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
                To = last.AddDays((7 - (int)last.DayOfWeek) % 7);
                Entries = await EntriesAsync(From, To, ct);
                break;
            case "year":
                ShownYear = Year is >= 2000 and <= 2100 ? Year.Value : today.Year;
                Years = await employees.YearsAsync(ShownYear, ct);
                break;
            default:
                if (CanApprove)
                {
                    Open = [.. (await absences.ListAsync(new AbsenceQuery(Status: AbsenceStatus.Requested), ct)).Where(a => a.Actions.Contains(AbsenceService.ApproveAction)).OrderBy(a => a.FromDate)];
                }

                var definition = await absences.ListDefinitionAsync(ct);
                var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
                List = ListViews.Page(definition, state, await absences.ListAsync(state.Request, ct), StaffPaths.Absences);
                break;
        }

        return Page();
    }

    /// <summary>The entries of the calendar from <paramref name="from"/> to <paramref name="to"/>, for a month the person turns to.</summary>
    public async Task<IActionResult> OnGetEntriesAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (!CanRead)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return from.Year is < 1999 or > 2101 || to < from || to.DayNumber - from.DayNumber > MostDays
            ? BadRequest()
            : new JsonResult(await EntriesAsync(from, to, ct), Json);
    }

    /// <summary>Approves or rejects a request.</summary>
    public async Task<IActionResult> OnPostDecideAsync(Guid absence, bool approve, CancellationToken ct)
    {
        try
        {
            var decided = await absences.DecideAsync(absence, approve, null, ct);
            Flash(Text.T(approve ? "staff.Absence.Approved" : "staff.Absence.Rejected", decided.EmployeeName));
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect(StaffPaths.Absences);
    }

    /// <summary>What the calendar shows: the holidays, and the absences that are asked for or approved, each with its first and last day.</summary>
    private async Task<IReadOnlyList<CalendarEntry>> EntriesAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var entries = new List<CalendarEntry>();
        for (var year = from.Year; year <= to.Year; year++)
        {
            entries.AddRange((await holidays.ListAsync(year, ct)).Where(h => h.Date >= from && h.Date <= to).Select(h => new CalendarEntry(
                h.Id, h.Name, StaffPaths.DateValue(h.Date), StaffPaths.DateValue(h.Date), "plain", Text.T("staff.Calendar.Holiday"), StaffPaths.Holidays + "?year=" + h.Date.Year)));
        }

        entries.AddRange((await absences.ListAsync(new AbsenceQuery(From: from, To: to), ct))
            .Where(a => a.Status is AbsenceStatus.Requested or AbsenceStatus.Approved)
            .OrderBy(a => a.FromDate).ThenBy(a => a.EmployeeName, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new CalendarEntry(
                a.Id,
                a.EmployeeName + " \u00b7 " + Text.T(StaffPaths.KindKey(a.Kind)),
                StaffPaths.DateValue(a.FromDate),
                StaffPaths.DateValue(a.ToDate),
                a.Status == AbsenceStatus.Requested ? "warn" : "ok",
                Text.T(StaffPaths.StatusKey(a.Status)),
                StaffPaths.Absence(a.Id))));
        return entries;
    }

    /// <summary>An entry of the calendar as MatUi's schedule reads it.</summary>
    /// <param name="Id">The absence or the holiday.</param>
    /// <param name="Title">Who and why, or the name of the holiday.</param>
    /// <param name="Start">The first day (<c>yyyy-MM-dd</c>).</param>
    /// <param name="End">The last day.</param>
    /// <param name="Tone">The tone: <c>warn</c> waits for a decision, <c>ok</c> is approved, <c>plain</c> is a holiday.</param>
    /// <param name="Status">The status in words.</param>
    /// <param name="Url">The page behind it.</param>
    public sealed record CalendarEntry(Guid Id, string Title, string Start, string End, string Tone, string Status, string Url);
}
