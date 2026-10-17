using MatBiz.Modules.Projects.Data;
using MatBiz.Modules.Projects.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Projects.Pages;

/// <summary>The hours of the signed-in person in a week (the days with their sums), and booking on any running project.</summary>
[RequirePermission(ProjectsModule.Permissions.Book)]
public sealed class TimesModel(ProjectService projects, ProjectsDbContext db, IPlatformContext platform) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public DateOnly? Week { get; set; }

    [BindProperty]
    public long ProjectId { get; set; }

    [BindProperty]
    public DateOnly? WorkDate { get; set; }

    [BindProperty]
    public decimal? Hours { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    public DateOnly Monday { get; private set; }

    public List<TimeEntry> Entries { get; private set; } = [];

    public List<SelectListItem> Projects { get; private set; } = [];

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (platform.UserId is null)
        {
            return Forbid();
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var result = await projects.BookAsync(new TimeInput(ProjectId, WorkDate, Hours ?? 0, Description), HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Error = result.Errors.Values.First();
            await LoadAsync();
            return Page();
        }

        Flash("Die Zeit ist gebucht.");
        return Redirect($"/projects/Times?week={Fmt.Iso(result.Value!.WorkDate)}");
    }

    private async Task LoadAsync()
    {
        var day = Week ?? projects.Today;
        Monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        var sunday = Monday.AddDays(6);
        Entries = await db.TimeEntry.AsNoTracking().Include(t => t.Project)
            .Where(t => t.UserId == platform.UserId && t.WorkDate >= Monday && t.WorkDate <= sunday).OrderBy(t => t.WorkDate).ThenBy(t => t.Id).ToListAsync(HttpContext.RequestAborted);
        Projects = [.. (await projects.Query().Where(p => p.Status == ProjectStatus.Active || p.Status == ProjectStatus.Planned).OrderBy(p => p.Name).ToListAsync(HttpContext.RequestAborted))
            .Select(p => new SelectListItem($"{p.Name} ({p.Number})", p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))];
        ViewData["ActiveHref"] = "/projects/Times";
        Head("Meine Zeiten", $"Woche vom {Fmt.Date(Monday)} bis {Fmt.Date(sunday)} · {Fmt.Number(Entries.Sum(e => e.Hours), 2)} h", ("Projekte", "/projects"), ("Meine Zeiten", null));
    }
}
