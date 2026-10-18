using MatBiz.Modules.Tasks.Data;
using MatBiz.Modules.Tasks.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Tasks.Pages;

/// <summary>A task: what, until when, who, about which record; done or open again with one click; the comments.</summary>
[RequirePermission(TasksModule.Permissions.Read)]
public sealed class DetailsModel(TaskService tasks, IPlatformContext platform, IUserDirectory users, IRecordLinks links, ICustomFields customFields) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public string? CommentText { get; set; }

    public TaskItem Task { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public IReadOnlyDictionary<long, string> Names { get; private set; } = new Dictionary<long, string>();

    public DateOnly Today => tasks.Today;

    /// <summary>The page of the record the task is about, when its module knows it and is on.</summary>
    public MatBiz.Sdk.Modules.RecordPageDefinition? Reference => links.Find(Task.ReferenceType);

    public bool CanWrite => platform.Has(TasksModule.Permissions.Write);

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostDoneAsync(bool done)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        if (await tasks.SetDoneAsync(Id, done, HttpContext.RequestAborted) is null)
        {
            return NotFound();
        }

        Flash(done ? "Die Aufgabe ist erledigt." : "Die Aufgabe ist wieder offen.");
        return Redirect($"/tasks/Details?id={Id}");
    }

    public async Task<IActionResult> OnPostCommentAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = await tasks.AddCommentAsync(Id, CommentText, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty) || !await LoadAsync())
            {
                return NotFound();
            }

            ModelState.AddModelError(nameof(CommentText), result.Errors.Values.First());
            return Page();
        }

        Flash("Der Kommentar ist gespeichert.");
        return Redirect($"/tasks/Details?id={Id}#comments");
    }

    private async Task<bool> LoadAsync()
    {
        if (await tasks.FindAsync(Id, HttpContext.RequestAborted) is not { } task)
        {
            return false;
        }

        Task = task;
        CustomValues = await customFields.DisplayAsync(TasksModule.Records.Task, task.CustomValues, HttpContext.RequestAborted);
        var ids = task.Comments.Select(c => c.CreateUserId).Append(task.AssigneeUserId).Append(task.CreateUserId).OfType<long>();
        Names = await users.NamesAsync(ids, HttpContext.RequestAborted);
        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/tasks";
        Head(task.Title, null, ("Workflow", null), ("Aufgaben", "/tasks"), (task.Title, null));
        return true;
    }
}
