using System.Globalization;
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
/// with filters, K-12), <c>calendar</c> (a month as a table of employees and days, <c>?month=yyyy-MM</c>) and <c>year</c> (the figures of every
/// employee, <c>?year=</c>). The calendar and the year need <see cref="StaffModule.Read"/>.
/// </summary>
public sealed class IndexModel(AbsenceService absences, EmployeeService employees, SavedViewService views, IBizHost host) : UiPageModel
{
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

    /// <summary>The calendar of the month.</summary>
    public AbsenceCalendarDto? Calendar { get; private set; }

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
                var first = DateOnly.TryParseExact(Month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ? month : new DateOnly(today.Year, today.Month, 1);
                Calendar = await absences.CalendarAsync(first.Year, first.Month, ct);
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
}
