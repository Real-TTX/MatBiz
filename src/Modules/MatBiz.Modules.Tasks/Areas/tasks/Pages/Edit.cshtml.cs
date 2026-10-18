using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Tasks.Data;
using MatBiz.Modules.Tasks.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using TaskStatus = MatBiz.Modules.Tasks.Data.TaskStatus;

namespace MatBiz.Modules.Tasks.Pages;

/// <summary>
/// Creates and changes a task. Another module can open it with a reference (<c>?referenceType=crm.customer&amp;referenceId=42&amp;referenceLabel=…</c>),
/// the task is then about that record. The reason appears only for a cancelled task.
/// </summary>
[RequirePermission(TasksModule.Permissions.Write)]
public sealed class EditModel(TaskService tasks, IPlatformContext platform, IUserDirectory users, IRecordLinks links, ICustomFields customFields) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Was ist zu tun?")]
        public string Title { get; set; } = "";

        [Display(Name = "Beschreibung")]
        public string? Description { get; set; }

        [Display(Name = "Status")]
        public TaskStatus Status { get; set; } = TaskStatus.Open;

        [Display(Name = "Priorität")]
        public TaskPriority Priority { get; set; } = TaskPriority.Normal;

        [Display(Name = "Fällig am")]
        public DateOnly? DueDate { get; set; }

        [Display(Name = "Zuständig")]
        public long? AssigneeUserId { get; set; }

        public string? ReferenceType { get; set; }

        public long? ReferenceId { get; set; }

        public string? ReferenceLabel { get; set; }

        [Display(Name = "Grund des Abbruchs")]
        public string? CancelReason { get; set; }

        [Display(Name = "Schlagwörter")]
        public string? Tags { get; set; }

        public TaskInput ToInput() => new()
        {
            Title = Title,
            Description = Description,
            Status = Status,
            Priority = Priority,
            DueDate = DueDate,
            AssigneeUserId = AssigneeUserId,
            ReferenceType = ReferenceType,
            ReferenceId = ReferenceId,
            ReferenceLabel = ReferenceLabel,
            CancelReason = CancelReason,
            Tags = (Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public TaskItem? Task { get; private set; }

    public bool CanDelete => platform.Has(TasksModule.Permissions.Delete);

    /// <summary>The page of the record a new task is about (where "Zurück" goes).</summary>
    public string? ReferenceHref => links.Href(Input.ReferenceType, Input.ReferenceId);

    public List<SelectListItem> Statuses { get; } = Options.Of<TaskStatus>(Labels.Of);

    public List<SelectListItem> Priorities { get; } = Options.Of<TaskPriority>(Labels.Of);

    public List<SelectListItem> People { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string? referenceType, long? referenceId, string? referenceLabel)
    {
        if (Id is not null)
        {
            Task = await tasks.FindAsync(Id.Value);
            if (Task is null)
            {
                return NotFound();
            }

            var t = Task;
            Input = new InputModel
            {
                Title = t.Title, Description = t.Description, Status = t.Status, Priority = t.Priority, DueDate = t.DueDate, AssigneeUserId = t.AssigneeUserId,
                ReferenceType = t.ReferenceType, ReferenceId = t.ReferenceId, ReferenceLabel = t.ReferenceLabel, CancelReason = t.CancelReason,
                Tags = string.Join(", ", t.Tags),
            };
        }
        else
        {
            Input.DueDate = tasks.DefaultDueDate;
            Input.AssigneeUserId = platform.UserId;
            if (referenceType is not null && referenceId is not null && References.IsValidType(referenceType))
            {
                Input.ReferenceType = referenceType;
                Input.ReferenceId = referenceId;
                Input.ReferenceLabel = referenceLabel;
            }
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var result = Id is { } id
            ? await tasks.UpdateAsync(id, Input.ToInput() with { CustomPost = CustomFieldPost.Read(Request.Form) }, HttpContext.RequestAborted)
            : await tasks.CreateAsync(Input.ToInput() with { CustomPost = CustomFieldPost.Read(Request.Form) }, HttpContext.RequestAborted);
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

            Task = Id is null ? null : await tasks.FindAsync(Id.Value);
            await PrepareAsync();
            return Page();
        }

        Flash(Id is null ? $"„{result.Value!.Title}“ ist angelegt." : $"„{result.Value!.Title}“ ist gespeichert.");
        return Redirect($"/tasks/Details?id={result.Value.Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanDelete)
        {
            return Forbid();
        }

        if (Id is { } id && await tasks.DeleteAsync(id, HttpContext.RequestAborted))
        {
            Flash("Die Aufgabe ist gelöscht.");
        }

        return Redirect("/tasks");
    }

    public CustomFieldForm CustomForm { get; private set; } = new(TasksModule.Records.Task, []);

    private async Task PrepareAsync()
    {
        var posted = Request.HasFormContentType ? CustomFieldPost.Read(Request.Form) : null;
        var errors = ModelState.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) && e.Value is { Errors.Count: > 0 })
            .ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value!.Errors[0].ErrorMessage);
        CustomForm = await customFields.FormAsync(TasksModule.Records.Task, Task?.CustomValues, posted, errors, HttpContext.RequestAborted);
        var title = Task is null ? "Neue Aufgabe" : Task.Title;
        ViewData["ActiveHref"] = "/tasks";
        Head(title, Input.ReferenceType is null ? null : References.Describe(links, Input.ReferenceType, Input.ReferenceId, Input.ReferenceLabel),
            ("Workflow", null), ("Aufgaben", "/tasks"), (title, null));
        People = [.. (await users.MembersAsync(HttpContext.RequestAborted)).Select(u => new SelectListItem(u.Name, u.Id.ToString(CultureInfo.InvariantCulture)))];
    }
}
