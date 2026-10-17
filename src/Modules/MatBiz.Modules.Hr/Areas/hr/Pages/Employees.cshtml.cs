using System.Globalization;
using MatBiz.Modules.Hr.Data;
using MatBiz.Modules.Hr.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Hr.Pages;

/// <summary>The employees with this year's hours and vacation; a form to add or change one (the right "Personal verwalten").</summary>
[RequirePermission(HrModule.Permissions.Read)]
public sealed class EmployeesModel(HrService hr, IPlatformContext platform, IUserDirectory users) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public EmployeeInput Input { get; set; } = new();

    public List<(Employee Employee, EmployeeYear Year)> Rows { get; private set; } = [];

    public List<SelectListItem> Accounts { get; private set; } = [];

    public bool CanManage => platform.Has(HrModule.Permissions.Manage);

    public string? Error { get; private set; }

    public async Task OnGetAsync()
    {
        if (Id is { } id && await hr.FindAsync(id, HttpContext.RequestAborted) is { } e)
        {
            Input = new EmployeeInput
            {
                FirstName = e.FirstName, LastName = e.LastName, UserId = e.UserId, Email = e.Email, Position = e.Position, Department = e.Department,
                EntryDate = e.EntryDate, ExitDate = e.ExitDate, WeeklyHours = e.WeeklyHours, VacationDays = e.VacationDays,
            };
        }

        await LoadAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!CanManage)
        {
            return Forbid();
        }

        var (employee, errors) = await hr.SaveAsync(Id, Input, HttpContext.RequestAborted);
        if (employee is null)
        {
            Error = string.Join(" ", errors.Values);
            await LoadAsync();
            return Page();
        }

        Flash($"{employee.FullName} ({employee.PersonnelNumber}) ist gespeichert.");
        return Redirect("/hr/Employees");
    }

    private async Task LoadAsync()
    {
        Head("Mitarbeiter", platform.TenantName, ("Personal", null), ("Mitarbeiter", null));
        foreach (var e in await hr.Employees().OrderBy(e => e.LastName).ThenBy(e => e.FirstName).ToListAsync(HttpContext.RequestAborted))
        {
            Rows.Add((e, await hr.YearAsync(e, hr.Today.Year, HttpContext.RequestAborted)));
        }

        Accounts = [.. (await users.MembersAsync(HttpContext.RequestAborted)).Select(u => new SelectListItem(u.Name, u.Id.ToString(CultureInfo.InvariantCulture)))];
    }
}
