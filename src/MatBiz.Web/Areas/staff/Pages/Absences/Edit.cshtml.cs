using MatBiz.Contracts;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Staff.Pages.Absences;

/// <summary>
/// One absence (<c>/staff/Absences/Edit?id=</c>): what it is, with "Genehmigen" and "Ablehnen" for an approver and "Zurückziehen" while allowed.
/// Without an id the form of a new request (vacation, sick leave, other) for oneself, or with <see cref="StaffModule.Manage"/> for any employee.
/// </summary>
public sealed class EditModel(AbsenceService absences, EmployeeService employees, IBizHost host) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The employee of a new absence (empty: oneself).</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Employee { get; set; }

    [BindProperty]
    public AbsenceKind Kind { get; set; }

    [BindProperty]
    public DateOnly? FromDate { get; set; }

    [BindProperty]
    public DateOnly? ToDate { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    /// <summary>The word of a decision.</summary>
    [BindProperty]
    public string? Decision { get; set; }

    /// <summary>The absence shown.</summary>
    public AbsenceDto? Absence { get; private set; }

    /// <summary>Whether the person sees the absences of everybody; the page leads back to "Meine Zeit" else.</summary>
    public bool SeesList => host.Actor.Has(StaffModule.Read);

    /// <summary>The kinds to choose from.</summary>
    public IReadOnlyList<Choice> Kinds { get; private set; } = [];

    /// <summary>The employees to choose from (with <see cref="StaffModule.Manage"/>).</summary>
    public IReadOnlyList<Choice> Employees { get; private set; } = [];

    /// <summary>The employee of the one who acts.</summary>
    public EmployeeDto? Me { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    /// <summary>Asks for the absence of the form.</summary>
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (FromDate is null || ToDate is null)
        {
            AddError(FromDate is null ? nameof(FromDate) : nameof(ToDate), Text.T("staff.Error.DateRequired"));
            return await LoadAsync(ct);
        }

        AbsenceDto created;
        try
        {
            created = await absences.RequestAsync(Employee, new AbsenceInput { Kind = Kind, FromDate = FromDate.Value, ToDate = ToDate.Value, Note = Note }, ct);
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code != "no_company")
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await LoadAsync(ct);
        }

        Flash(Text.T(created.Status == AbsenceStatus.Requested ? "staff.Absence.Requested" : "staff.Absence.Reported"));
        return Redirect(StaffPaths.Absence(created.Id));
    }

    /// <summary>Approves or rejects the request.</summary>
    public async Task<IActionResult> OnPostDecideAsync(bool approve, CancellationToken ct) => await ActAsync(async id =>
    {
        await absences.DecideAsync(id, approve, Decision, ct);
        Flash(Text.T(approve ? "staff.Absence.ApprovedShort" : "staff.Absence.RejectedShort"));
    });

    /// <summary>Withdraws the absence.</summary>
    public async Task<IActionResult> OnPostWithdrawAsync(CancellationToken ct) => await ActAsync(async id =>
    {
        await absences.WithdrawAsync(id, ct);
        Flash(Text.T("staff.Absence.Withdrawn"));
    });

    private async Task<IActionResult> ActAsync(Func<Guid, Task> action)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await action(id);
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect(StaffPaths.Absence(id));
    }

    private async Task<IActionResult> LoadAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            try
            {
                Absence = await absences.GetAsync(id, ct);
            }
            catch (BizException ex) when (ex.Code == "forbidden")
            {
                return StatusCode(StatusCodes.Status403Forbidden);
            }

            return Absence is null ? NotFound() : Page();
        }

        if (!host.Actor.Has(StaffModule.Self) && !host.Actor.Has(StaffModule.Manage))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        Me = await employees.MeAsync(ct);
        Kinds = [.. Enum.GetValues<AbsenceKind>().Select(k => new Choice(k.ToString(), Text.T("staff.Kind." + k)))];
        if (host.Actor.Has(StaffModule.Manage) && host.Actor.Has(StaffModule.Read))
        {
            Employees = [.. (await employees.ListAsync(new EmployeeQuery(ActiveOnly: true), ct)).Select(e => new Choice(e.Id.ToString("D"), e.Name))];
            Employee ??= Me?.Id ?? (Employees.Count > 0 ? Guid.Parse(Employees[0].Value) : null);
        }

        var today = await employees.TodayAsync(ct);
        FromDate ??= today;
        ToDate ??= FromDate;
        return Page();
    }
}
