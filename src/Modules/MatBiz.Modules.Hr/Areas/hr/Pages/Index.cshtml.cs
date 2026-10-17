using MatBiz.Modules.Hr.Data;
using MatBiz.Modules.Hr.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Hr.Pages;

/// <summary>"Meine Zeit": clock in and out, the hours of this week, the balance of the year, vacation left, requesting an absence.</summary>
[RequirePermission(HrModule.Permissions.Self)]
public sealed class IndexModel(HrService hr) : PageModelBase
{
    [BindProperty]
    public int? BreakMinutes { get; set; }

    [BindProperty]
    public AbsenceKind Kind { get; set; } = AbsenceKind.Vacation;

    [BindProperty]
    public DateOnly? FromDate { get; set; }

    [BindProperty]
    public DateOnly? ToDate { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    public Employee? Me { get; private set; }

    public List<WorkSession> Week { get; private set; } = [];

    public EmployeeYear? Year { get; private set; }

    public List<Absence> MyAbsences { get; private set; } = [];

    public WorkSession? Open => Week.FirstOrDefault(s => s.End is null);

    public TimeOnly Now => hr.Now;

    public List<SelectListItem> Kinds { get; } = Options.Of<AbsenceKind>(Labels.Of);

    public string? Error { get; private set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostInAsync() => await DoneAsync(await hr.ClockInAsync(HttpContext.RequestAborted), "Eingestempelt.");

    public async Task<IActionResult> OnPostOutAsync() => await DoneAsync(await hr.ClockOutAsync(BreakMinutes, HttpContext.RequestAborted), "Ausgestempelt.");

    public async Task<IActionResult> OnPostAbsenceAsync()
    {
        if (await hr.MeAsync(HttpContext.RequestAborted) is not { } me)
        {
            return await DoneAsync("Für dein Konto gibt es keinen Mitarbeiter-Eintrag.", null);
        }

        var (_, error) = await hr.RequestAbsenceAsync(me.Id, new AbsenceInput(Kind, FromDate ?? hr.Today, ToDate ?? FromDate ?? hr.Today, Note), HttpContext.RequestAborted);
        return await DoneAsync(error, Kind == AbsenceKind.Sick ? "Die Krankmeldung ist eingetragen." : "Der Antrag ist gestellt.");
    }

    private async Task<IActionResult> DoneAsync(string? error, string? success)
    {
        if (error is null)
        {
            Flash(success!);
            return Redirect("/hr");
        }

        Error = error;
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        Head("Meine Zeit", Fmt.Date(hr.Today), ("Personal", null), ("Meine Zeit", null));
        Me = await hr.MeAsync(HttpContext.RequestAborted);
        if (Me is null)
        {
            return;
        }

        var monday = hr.Today.AddDays(-(((int)hr.Today.DayOfWeek + 6) % 7));
        Week = await hr.SessionsAsync(Me.Id, monday, monday.AddDays(6), HttpContext.RequestAborted);
        if (Week.All(s => s.End is not null))
        {
            var older = await hr.SessionsAsync(Me.Id, monday.AddDays(-30), monday.AddDays(-1), HttpContext.RequestAborted);
            Week.InsertRange(0, older.Where(s => s.End is null));
        }

        Year = await hr.YearAsync(Me, hr.Today.Year, HttpContext.RequestAborted);
        MyAbsences = await hr.Absences().Where(a => a.EmployeeId == Me.Id && a.ToDate >= hr.Today.AddDays(-60)).OrderBy(a => a.FromDate).ToListAsync(HttpContext.RequestAborted);
    }
}
