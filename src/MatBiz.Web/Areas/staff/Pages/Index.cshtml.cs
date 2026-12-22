using MatBiz.Contracts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Staff;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Staff.Pages;

/// <summary>
/// "Meine Zeit" (<c>/staff</c>): clock in and out, the times of the week (another week with <c>?week=</c>), enter a time afterwards, vacation left,
/// sick days and the balance of the year, one's own absences with "Zurückziehen" and the way to a new request. With the module "Projekte" on, a
/// link to the times on projects.
/// </summary>
[RequireRight(StaffModule.Self)]
public sealed class IndexModel(EmployeeService employees, WorkTimeService times, AbsenceService absences, IModules modules, IBizHost host) : UiPageModel
{
    /// <summary>The Monday of the week shown (<c>yyyy-MM-dd</c>); empty for this week.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? Week { get; set; }

    /// <summary>The break given when clocking out (minutes); empty takes the default break.</summary>
    [BindProperty]
    public int? BreakMinutes { get; set; }

    /// <summary>The day of a time entered afterwards.</summary>
    [BindProperty]
    public DateOnly? WorkDate { get; set; }

    /// <summary>When the person came.</summary>
    [BindProperty]
    public TimeOnly? Start { get; set; }

    /// <summary>When the person went.</summary>
    [BindProperty]
    public TimeOnly? End { get; set; }

    /// <summary>The break of a time entered afterwards.</summary>
    [BindProperty]
    public int? SessionBreak { get; set; }

    /// <summary>A note of a time entered afterwards.</summary>
    [BindProperty]
    public string? Note { get; set; }

    /// <summary>The employee of the account; null for none.</summary>
    public EmployeeDto? Me { get; private set; }

    /// <summary>Whether the person is at work now.</summary>
    public ClockStateDto Clock { get; private set; } = new(null, null, false, null, null, null, 0);

    /// <summary>Today in the company's time zone.</summary>
    public DateOnly Today { get; private set; }

    /// <summary>The Monday of the week shown.</summary>
    public DateOnly Monday { get; private set; }

    /// <summary>The times of the week shown.</summary>
    public IReadOnlyList<WorkSessionDto> Sessions { get; private set; } = [];

    /// <summary>The figures of this year.</summary>
    public YearSummaryDto? Year { get; private set; }

    /// <summary>The person's absences of this year and later.</summary>
    public IReadOnlyList<AbsenceDto> Absences { get; private set; } = [];

    /// <summary>Whether the module "Projekte" is on (then a link to the times on projects).</summary>
    public bool ProjectsOn => modules.IsOn(ModuleIds.Projects, host.Actor.CompanyId);

    /// <summary>Whether the person may see everybody (a link to the employees).</summary>
    public bool CanRead => host.Actor.Has(StaffModule.Read);

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    /// <summary>Clocks in.</summary>
    public async Task<IActionResult> OnPostClockInAsync(CancellationToken ct) => await RunAsync(async () =>
    {
        var state = await times.ClockInAsync(ct);
        Flash(Text.T("staff.Clock.InDone", StaffPaths.Time(state.Since)));
    });

    /// <summary>Clocks out with the break given (or the default break).</summary>
    public async Task<IActionResult> OnPostClockOutAsync(CancellationToken ct) => await RunAsync(async () =>
    {
        var session = await times.ClockOutAsync(BreakMinutes, ct);
        Flash(Text.T("staff.Clock.OutDone", StaffPaths.Time(session.End), StaffPaths.Hours(session.Hours)));
    });

    /// <summary>Enters a time afterwards.</summary>
    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        if (WorkDate is null || Start is null || End is null)
        {
            AddError(WorkDate is null ? nameof(WorkDate) : Start is null ? nameof(Start) : nameof(End), Text.T("staff.Error.TimeRequired"));
            await LoadAsync(ct);
            return Page();
        }

        try
        {
            await times.AddSessionAsync(new WorkSessionInput { WorkDate = WorkDate.Value, Start = Start.Value, End = End.Value, BreakMinutes = SessionBreak, Note = Note }, ct);
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(Field(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(ct);
            return Page();
        }

        Flash(Text.T("staff.Session.Added"));
        return Redirect(Back());
    }

    /// <summary>Withdraws one of the person's absences.</summary>
    public async Task<IActionResult> OnPostWithdrawAsync(Guid absence, CancellationToken ct) => await RunAsync(async () =>
    {
        await absences.WithdrawAsync(absence, ct);
        Flash(Text.T("staff.Absence.Withdrawn"));
    });

    private async Task<IActionResult> RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return Redirect(Back());
    }

    private string Back() => StaffPaths.MyTime + (Week is { } week ? "?week=" + StaffPaths.DateValue(week) : string.Empty);

    // the form's names for the fields of the service
    private static string? Field(string? field) => field switch
    {
        nameof(WorkSessionInput.BreakMinutes) => nameof(SessionBreak),
        _ => field,
    };

    private async Task LoadAsync(CancellationToken ct)
    {
        Today = await employees.TodayAsync(ct);
        var monday = Week ?? Today;
        Monday = monday.AddDays(-(((int)monday.DayOfWeek + 6) % 7));
        WorkDate ??= Today;
        Me = await employees.MeAsync(ct);
        Clock = await times.StateAsync(ct);
        if (Me is null)
        {
            return;
        }

        Sessions = await times.SessionsAsync(Me.Id, Monday, Monday.AddDays(6), ct);
        Year = await employees.YearAsync(Me.Id, Today.Year, ct);
        Absences = [.. (await absences.ListAsync(new AbsenceQuery(Me.Id), ct)).Where(a => a.ToDate.Year >= Today.Year).OrderBy(a => a.FromDate)];
    }
}
