using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Tasks.Data;
using MatBiz.Modules.Tasks.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Tasks.Pages.Rules;

/// <summary>Creates, changes and deletes a workflow rule. The days until due appear only when the task should have a due date.</summary>
[RequirePermission(TasksModule.Permissions.Rules)]
public sealed class EditModel(TaskService tasks, IUserDirectory users) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Display(Name = "Aktiv")]
        public bool IsActive { get; set; } = true;

        [Display(Name = "Wenn dieses Ereignis eintritt")]
        public string EventType { get; set; } = "";

        [Display(Name = "Titel der Aufgabe")]
        public string TitleTemplate { get; set; } = "";

        [Display(Name = "Beschreibung")]
        public string? DescriptionTemplate { get; set; }

        [Display(Name = "Priorität")]
        public TaskPriority Priority { get; set; } = TaskPriority.Normal;

        [Display(Name = "Zuständig")]
        public long? AssigneeUserId { get; set; }

        [Display(Name = "Mit Fälligkeit")]
        public bool HasDue { get; set; } = true;

        [Display(Name = "Fällig nach (Tage)")]
        public int? DueInDays { get; set; } = 3;
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public TaskRule? Rule { get; private set; }

    public List<SelectListItem> Events { get; private set; } = [];

    public List<SelectListItem> Priorities { get; } = Options.Of<TaskPriority>(Labels.Of);

    public List<SelectListItem> People { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            Rule = await tasks.FindRuleAsync(id, HttpContext.RequestAborted);
            if (Rule is null)
            {
                return NotFound();
            }

            var r = Rule;
            Input = new InputModel
            {
                Name = r.Name, IsActive = r.IsActive, EventType = r.EventType, TitleTemplate = r.TitleTemplate, DescriptionTemplate = r.DescriptionTemplate,
                Priority = r.Priority, AssigneeUserId = r.AssigneeUserId, HasDue = r.DueInDays is not null, DueInDays = r.DueInDays ?? 3,
            };
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var input = new RuleInput
        {
            Name = Input.Name, IsActive = Input.IsActive, EventType = Input.EventType, TitleTemplate = Input.TitleTemplate,
            DescriptionTemplate = Input.DescriptionTemplate, Priority = Input.Priority, AssigneeUserId = Input.AssigneeUserId,
            DueInDays = Input.HasDue ? Input.DueInDays ?? 0 : null,
        };
        var result = await tasks.SaveRuleAsync(Id, input, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty))
            {
                return NotFound();
            }

            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError("Input." + field, message);
            }

            Rule = Id is null ? null : await tasks.FindRuleAsync(Id.Value, HttpContext.RequestAborted);
            await PrepareAsync();
            return Page();
        }

        Flash($"Die Regel „{result.Value!.Name}“ ist gespeichert.");
        return Redirect("/tasks/Rules");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (Id is { } id && await tasks.DeleteRuleAsync(id, HttpContext.RequestAborted))
        {
            Flash("Die Regel ist gelöscht. Ihre Aufgaben bleiben.");
        }

        return Redirect("/tasks/Rules");
    }

    private async Task PrepareAsync()
    {
        var title = Rule is null ? "Neue Regel" : Rule.Name;
        ViewData["ActiveHref"] = "/tasks/Rules";
        ViewData["Width"] = "narrow";
        Head(title, null, ("Workflow", null), ("Regeln", "/tasks/Rules"), (title, null));
        Events = [.. tasks.EventTypes.Select(e => new SelectListItem($"{e.Type} – {e.Description}", e.Type))];
        People = [.. (await users.MembersAsync(HttpContext.RequestAborted)).Select(u => new SelectListItem(u.Name, u.Id.ToString(CultureInfo.InvariantCulture)))];
    }
}
