using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Texts;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Web.Fields;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Staff.Pages.Employees;

/// <summary>
/// Creates or changes an employee (<c>/staff/Employees/Edit</c>, <c>?id=</c> for one that exists): name, address, position, department, entry and
/// exit, weekly hours, working days, vacation days, the account the person clocks in with (members of the company that belong to no other
/// employee) and the custom fields; deletes it after a question. The personnel number comes from the number range.
/// </summary>
[RequireRight(StaffModule.Manage)]
public sealed class EditModel(EmployeeService employees, ICustomFields fields) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? FirstName { get; set; }

    [BindProperty]
    public string? LastName { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Position { get; set; }

    [BindProperty]
    public string? Department { get; set; }

    [BindProperty]
    public DateOnly? EntryDate { get; set; }

    [BindProperty]
    public DateOnly? ExitDate { get; set; }

    [BindProperty]
    public decimal? WeeklyHours { get; set; }

    /// <summary>The working days checked (<c>Mon</c>, <c>Tue</c> …).</summary>
    [BindProperty]
    public List<string> Workdays { get; set; } = [];

    [BindProperty]
    public int? VacationDays { get; set; }

    /// <summary>The account: its person id as text, empty for none.</summary>
    [BindProperty]
    public string? Person { get; set; }

    /// <summary>The revision the form shows.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The personnel number (an employee that exists).</summary>
    public string? Number { get; private set; }

    /// <summary>The name the employee had when the form was shown.</summary>
    [BindProperty]
    public string? Shown { get; set; }

    /// <summary>The accounts to choose from.</summary>
    public IReadOnlyList<Choice> Persons { get; private set; } = [];

    /// <summary>The custom fields.</summary>
    public CustomFieldFormDto Custom { get; private set; } = new(StaffModule.EmployeeType, []);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        string? json = null;
        if (Id is { } id)
        {
            if (await employees.FindAsync(id, ct) is not { } employee)
            {
                return NotFound();
            }

            (FirstName, LastName, Email, Position, Department) = (employee.FirstName, employee.LastName, employee.Email, employee.Position, employee.Department);
            (EntryDate, ExitDate, WeeklyHours, VacationDays, Revision) = (employee.EntryDate, employee.ExitDate, employee.WeeklyHours, employee.VacationDays, employee.Revision);
            Workdays = [.. employee.Workdays.Split(',', StringSplitOptions.RemoveEmptyEntries)];
            Person = employee.PersonId?.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Number = employee.PersonnelNumber;
            Shown = employee.Name;
            json = employee.CustomFields?.GetRawText();
        }
        else
        {
            Workdays = [.. StaffRules.DefaultWorkdaysText.Split(',')];
        }

        await LoadAsync(json, null, null, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var custom = CustomFieldForm.Read(Request.Form);
        var input = new EmployeeInput
        {
            FirstName = FirstName,
            LastName = LastName,
            Email = Email,
            Position = Position,
            Department = Department,
            EntryDate = EntryDate,
            ExitDate = ExitDate,
            WeeklyHours = WeeklyHours,
            VacationDays = VacationDays,
            Workdays = string.Join(',', Workdays),
            PersonId = long.TryParse(Person, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var person) ? person : null,
        };
        if (Workdays.Count == 0)
        {
            AddError(nameof(Workdays), Text.T("staff.Error.Workdays"));
            return await ShowAgainAsync(custom, null, ct);
        }

        EmployeeDto saved;
        try
        {
            saved = Id is { } id ? await employees.SaveAsync(id, input, Revision, custom, ct) : await employees.CreateAsync(input, custom, ct);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (EmployeeFieldsException ex)
        {
            CustomFieldForm.AddErrors(ModelState, ex.Errors, (key, args) => Text.T(key, args));
            return await ShowAgainAsync(custom, ex.Errors, ct);
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(ex is BizConflictException ? null : Field(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            return await ShowAgainAsync(custom, null, ct);
        }

        Flash(Text.T("staff.Employee.Saved", saved.Name, saved.PersonnelNumber));
        return Redirect(StaffPaths.Details(saved.Id));
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await employees.DeleteAsync(id, Revision, ct);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            return await ShowAgainAsync(CustomFieldForm.Read(Request.Form), null, ct);
        }

        Flash(Text.T("staff.Employee.Deleted"));
        return Redirect(StaffPaths.Employees);
    }

    private static string? Field(string? field) => field == nameof(EmployeeInput.PersonId) ? nameof(Person) : field;

    private async Task<IActionResult> ShowAgainAsync(IReadOnlyDictionary<string, string[]> posted, IReadOnlyDictionary<string, CustomFieldError>? errors, CancellationToken ct)
    {
        string? json = null;
        if (Id is { } id)
        {
            if (await employees.FindAsync(id, ct) is not { } employee)
            {
                return NotFound();
            }

            Number = employee.PersonnelNumber;
            json = employee.CustomFields?.GetRawText();
        }

        await LoadAsync(json, posted, errors, ct);
        return Page();
    }

    private async Task LoadAsync(string? json, IReadOnlyDictionary<string, string[]>? posted, IReadOnlyDictionary<string, CustomFieldError>? errors, CancellationToken ct)
    {
        Persons =
        [
            new Choice(string.Empty, Text.T("staff.Employee.NoAccount")),
            .. (await employees.FreePersonsAsync(Id, ct)).Select(p => new Choice(p.PersonId.ToString(System.Globalization.CultureInfo.InvariantCulture), p.Name + " (" + p.Email + ")")),
        ];
        Custom = await fields.FormAsync(StaffModule.EmployeeType, json, posted, errors, ct);
    }
}
