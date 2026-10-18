using MatBiz.Modules.Projects.Data;
using MatBiz.Modules.Projects.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Projects.Pages;

/// <summary>A project: progress against the budget, milestones (add, done/open), the hours booked (book your own).</summary>
[RequirePermission(ProjectsModule.Permissions.Read)]
public sealed class DetailsModel(ProjectService projects, IPlatformContext platform, IUserDirectory users, IRecordLinks links, ICustomFields customFields) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public string? MilestoneName { get; set; }

    [BindProperty]
    public DateOnly? MilestoneDue { get; set; }

    [BindProperty]
    public DateOnly? WorkDate { get; set; }

    [BindProperty]
    public decimal? Hours { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public bool Billable { get; set; } = true;

    public Project Project { get; private set; } = null!;

    public Progress Progress { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public IReadOnlyDictionary<long, string> Names { get; private set; } = new Dictionary<long, string>();

    public string? Error { get; private set; }

    public bool CanWrite => platform.Has(ProjectsModule.Permissions.Write);

    public bool CanBook => platform.Has(ProjectsModule.Permissions.Book) && platform.UserId is not null && ProjectService.TakesHours(Project);

    public string? CustomerHref => links.Href("crm.customer", Project.CustomerId);

    public DateOnly Today => projects.Today;

    public string Currency => projects.Currency;

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostMilestoneAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        return await DoneAsync(await projects.AddMilestoneAsync(Id, MilestoneName, MilestoneDue, HttpContext.RequestAborted), "Der Meilenstein ist angelegt.");
    }

    public async Task<IActionResult> OnPostToggleAsync(long milestoneId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await projects.ToggleMilestoneAsync(Id, milestoneId, HttpContext.RequestAborted);
        return Redirect($"/projects/Details?id={Id}");
    }

    public async Task<IActionResult> OnPostBookAsync()
    {
        if (!platform.Has(ProjectsModule.Permissions.Book))
        {
            return Forbid();
        }

        var result = await projects.BookAsync(new TimeInput(Id, WorkDate, Hours ?? 0, Description, Billable), HttpContext.RequestAborted);
        return await DoneAsync(result.Succeeded ? null : result.Errors.Values.First(), "Die Zeit ist gebucht.");
    }

    public async Task<IActionResult> OnPostRemoveTimeAsync(long entryId)
        => await DoneAsync(await projects.RemoveTimeAsync(entryId, HttpContext.RequestAborted), "Der Eintrag ist entfernt.");

    private async Task<IActionResult> DoneAsync(string? error, string success)
    {
        if (error is null)
        {
            Flash(success);
            return Redirect($"/projects/Details?id={Id}");
        }

        Error = error;
        return await LoadAsync() ? Page() : NotFound();
    }

    private async Task<bool> LoadAsync()
    {
        if (await projects.FindAsync(Id, HttpContext.RequestAborted) is not { } project)
        {
            return false;
        }

        Project = project;
        CustomValues = await customFields.DisplayAsync(ProjectsModule.Records.Project, project.CustomValues, HttpContext.RequestAborted);
        Progress = ProjectService.ProgressOf(project);
        Names = await users.NamesAsync(project.TimeEntries.Select(t => t.UserId).Append(project.ManagerUserId ?? 0), HttpContext.RequestAborted);
        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/projects";
        Head(project.Name, project.Number, ("Projekte", "/projects"), (project.Name, null));
        return true;
    }
}
