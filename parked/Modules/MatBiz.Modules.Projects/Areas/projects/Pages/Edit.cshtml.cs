using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Projects.Data;
using MatBiz.Modules.Projects.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Projects.Pages;

[RequirePermission(ProjectsModule.Permissions.Write)]
public sealed class EditModel(ProjectService projects, IUserDirectory users, IPlatformContext platform, ICustomFields customFields) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Name")] public string Name { get; set; } = "";
        [Display(Name = "Status")] public ProjectStatus Status { get; set; } = ProjectStatus.Planned;
        [Display(Name = "Kunde")] public string? CustomerName { get; set; }
        public long? CustomerId { get; set; }
        [Display(Name = "Projektleitung")] public long? ManagerUserId { get; set; }
        [Display(Name = "Beginn")] public DateOnly? StartDate { get; set; }
        [Display(Name = "Ende")] public DateOnly? EndDate { get; set; }
        [Display(Name = "Budget (Stunden)")] public decimal? BudgetHours { get; set; }
        [Display(Name = "Budget (Betrag)")] public decimal? BudgetAmount { get; set; }
        [Display(Name = "Stundensatz")] public decimal? HourlyRate { get; set; }
        [Display(Name = "Beschreibung")] public string? Description { get; set; }

        public ProjectInput ToInput() => new()
        {
            Name = Name, Status = Status, CustomerName = CustomerName, CustomerId = CustomerId, ManagerUserId = ManagerUserId, StartDate = StartDate, EndDate = EndDate,
            BudgetHours = BudgetHours, BudgetAmount = BudgetAmount, HourlyRate = HourlyRate, Description = Description,
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public List<SelectListItem> Statuses { get; } = Options.Of<ProjectStatus>(Labels.Of);

    public List<SelectListItem> People { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            if (await projects.FindAsync(id) is not { } p)
            {
                return NotFound();
            }

            Input = new InputModel
            {
                Name = p.Name, Status = p.Status, CustomerName = p.CustomerName, CustomerId = p.CustomerId, ManagerUserId = p.ManagerUserId, StartDate = p.StartDate,
                EndDate = p.EndDate, BudgetHours = p.BudgetHours, BudgetAmount = p.BudgetAmount, HourlyRate = p.HourlyRate, Description = p.Description,
            };
        }
        else
        {
            Input.ManagerUserId = platform.UserId;
            Input.StartDate = projects.Today;
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var posted = CustomFieldPost.Read(Request.Form);
        var result = await projects.SaveAsync(Id, Input.ToInput() with { CustomPost = posted }, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty))
            {
                return NotFound();
            }

            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) ? field : "Input." + field, message);
            }

            await PrepareAsync(posted, result.Errors.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal))
                .ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value));
            return Page();
        }

        Flash(Id is null ? $"Projekt {result.Value!.Number} ist angelegt." : "Gespeichert.");
        return Redirect($"/projects/Details?id={result.Value!.Id}");
    }

    public CustomFieldForm CustomForm { get; private set; } = new(ProjectsModule.Records.Project, []);

    private async Task PrepareAsync(IReadOnlyDictionary<string, string[]>? posted = null, IReadOnlyDictionary<string, string>? customErrors = null)
    {
        var stored = Id is { } id ? (await projects.FindAsync(id, HttpContext.RequestAborted))?.CustomValues : null;
        CustomForm = await customFields.FormAsync(ProjectsModule.Records.Project, stored, posted, customErrors, HttpContext.RequestAborted);
        var title = Id is null ? "Neues Projekt" : Input.Name;
        ViewData["ActiveHref"] = "/projects";
        Head(title, null, ("Projekte", "/projects"), (title, null));
        People = [.. (await users.MembersAsync(HttpContext.RequestAborted)).Select(u => new SelectListItem(u.Name, u.Id.ToString(CultureInfo.InvariantCulture)))];
    }
}
