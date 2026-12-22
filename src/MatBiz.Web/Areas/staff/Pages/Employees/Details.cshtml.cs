using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Staff;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Staff.Pages.Employees;

/// <summary>
/// An employee (<c>/staff/Employees/Details?id=</c>): the facts and custom fields, and the tabs "Zeiten" (a month, <c>?month=yyyy-MM</c>; with
/// <see cref="StaffModule.Manage"/> enter or correct a time, <c>?session=</c> picks one), "Abwesenheiten" (a year) and "Jahr" (the figures of a year,
/// <c>?year=</c>), beside the tabs of other modules (K-13); the history (K-14) holds every correction with its old and new value.
/// </summary>
[RequireRight(StaffModule.Read)]
public sealed class DetailsModel(
    EmployeeService employees,
    WorkTimeService times,
    AbsenceService absences,
    ICustomFields fields,
    AuditTrail audit,
    IRecordContributions contributions,
    IBizHost host) : UiPageModel
{
    /// <summary>The tab of the times.</summary>
    public const string TimesTab = "staff.times";

    /// <summary>The tab of the absences.</summary>
    public const string AbsencesTab = "staff.absences";

    /// <summary>The tab of the year.</summary>
    public const string YearTab = "staff.year";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The tab shown: <c>times</c>, <c>absences</c> or <c>year</c>.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    /// <summary>The month of the times (<c>yyyy-MM</c>).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Month { get; set; }

    /// <summary>The year of the absences and the figures.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Year { get; set; }

    /// <summary>The time being corrected.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Session { get; set; }

    [BindProperty]
    public DateOnly? WorkDate { get; set; }

    [BindProperty]
    public TimeOnly? Start { get; set; }

    [BindProperty]
    public TimeOnly? End { get; set; }

    [BindProperty]
    public int? BreakMinutes { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    public EmployeeDto Employee { get; private set; } = null!;

    /// <summary>The first day of the month shown.</summary>
    public DateOnly First { get; private set; }

    /// <summary>The year shown.</summary>
    public int ShownYear { get; private set; }

    public IReadOnlyList<WorkSessionDto> Sessions { get; private set; } = [];

    public IReadOnlyList<AbsenceDto> Absences { get; private set; } = [];

    public YearSummaryDto? Figures { get; private set; }

    public IReadOnlyList<CustomFieldDisplayDto> CustomValues { get; private set; } = [];

    public PageResult<AuditEntryDto>? History { get; private set; }

    public RecordTabsModel? Tabs { get; private set; }

    /// <summary>The key of the tab shown.</summary>
    public string Active => Tab switch
    {
        "absences" => AbsencesTab,
        "year" => YearTab,
        _ => TimesTab,
    };

    /// <summary>Whether the one who acts may change the employee and correct its times.</summary>
    public bool CanManage => host.Actor.Has(StaffModule.Manage);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    /// <summary>Enters a time or saves the correction of <see cref="Session"/>.</summary>
    public async Task<IActionResult> OnPostSessionAsync(CancellationToken ct)
    {
        if (WorkDate is null || Start is null || End is null)
        {
            AddError(WorkDate is null ? nameof(WorkDate) : Start is null ? nameof(Start) : nameof(End), Text.T("staff.Error.TimeRequired"));
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        var input = new WorkSessionInput { EmployeeId = Id, WorkDate = WorkDate.Value, Start = Start.Value, End = End.Value, BreakMinutes = BreakMinutes, Note = Note };
        try
        {
            if (Session is { } session)
            {
                await times.UpdateSessionAsync(session, input, Revision, ct);
            }
            else
            {
                await times.AddSessionAsync(input, ct);
            }
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code != "no_company")
        {
            AddError(ex is BizConflictException ? null : ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        Flash(Text.T(Session is null ? "staff.Session.Added" : "staff.Session.Corrected"));
        return Redirect(StaffPaths.Details(Id, "times") + "&month=" + WorkDate.Value.ToString("yyyy-MM", CultureInfo.InvariantCulture));
    }

    /// <summary>Removes the time <see cref="Session"/>.</summary>
    public async Task<IActionResult> OnPostRemoveAsync(CancellationToken ct)
    {
        if (Session is not { } session)
        {
            return NotFound();
        }

        try
        {
            await times.RemoveSessionAsync(session, Revision, ct);
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code != "no_company")
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        Flash(Text.T("staff.Session.Removed"));
        return Redirect(StaffPaths.Details(Id, "times") + (Month is null ? string.Empty : "&month=" + Month));
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await employees.FindAsync(Id, ct) is not { } employee)
        {
            return false;
        }

        Employee = employee;
        var today = await employees.TodayAsync(ct);
        First = DateOnly.TryParseExact(Month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ? month : new DateOnly(today.Year, today.Month, 1);
        ShownYear = Year is >= 2000 and <= 2100 ? Year.Value : today.Year;
        CustomValues = await fields.DisplayAsync(StaffModule.EmployeeType, employee.CustomFields?.GetRawText(), ct);
        var record = new RecordRef(StaffModule.EmployeeType, Id);
        History = await audit.HistoryAsync(record, ct: ct);
        Tabs = await RecordView.TabsAsync(
            contributions,
            record,
            [
                new RecordTabDto(TimesTab, Text.T("staff.Tab.Times"), "clock", StaffPaths.Details(Id, "times")),
                new RecordTabDto(AbsencesTab, Text.T("staff.Tab.Absences"), "calendar", StaffPaths.Details(Id, "absences")),
                new RecordTabDto(YearTab, Text.T("staff.Tab.Year"), "bar-chart", StaffPaths.Details(Id, "year")),
            ],
            Active,
            ct);
        switch (Active)
        {
            case AbsencesTab:
                Absences = await absences.ListAsync(new AbsenceQuery(Id, Year: ShownYear), ct);
                break;
            case YearTab:
                Figures = await employees.YearAsync(Id, ShownYear, ct);
                break;
            default:
                Sessions = await times.SessionsAsync(Id, First, First.AddMonths(1).AddDays(-1), ct);
                if (Session is { } chosen && Request.Method == HttpMethods.Get && Sessions.FirstOrDefault(s => s.Id == chosen) is { } s)
                {
                    (WorkDate, Start, End, BreakMinutes, Note, Revision) = (s.WorkDate, s.Start, s.End, s.BreakMinutes, s.Note, s.Revision);
                }

                WorkDate ??= today;
                break;
        }

        return true;
    }
}
