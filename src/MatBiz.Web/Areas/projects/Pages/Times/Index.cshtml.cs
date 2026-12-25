using MatBiz.Contracts;
using MatBiz.Contracts.Projects;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Projects.Pages.Times;

/// <summary>One's own hours (<c>/projects/Times?week=</c>): the stopwatch, quick booking, and the week with its sum per day.</summary>
[RequireRight(ProjectsModule.Book)]
public sealed class IndexModel(TimeService times, TimerService timer, IBizHost host) : ProjectPageModel(host)
{
    /// <summary>A day of the week shown; null for this week.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? Week { get; set; }

    [BindProperty]
    public Guid? ProjectId { get; set; }

    [BindProperty]
    public DateOnly? WorkDate { get; set; }

    [BindProperty]
    public decimal? Hours { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public bool Billable { get; set; } = true;

    /// <summary>The week; null for who has no hours of their own.</summary>
    public TimeWeekDto? Shown { get; private set; }

    /// <summary>The stopwatch; null when none runs.</summary>
    public TimerDto? Timer { get; private set; }

    /// <summary>The projects hours can be booked on.</summary>
    public IReadOnlyList<Choice> Projects { get; private set; } = [];

    /// <summary>Today in the company.</summary>
    public DateOnly Today { get; private set; }

    /// <summary>Whether the one who acts sees the hours of others.</summary>
    public bool SeesEverybody => times.SeesEverybody;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(() => ShowAsync(ct), BackTo(ProjectsModule.Pages));

    /// <summary>Books hours by hand.</summary>
    public Task<IActionResult> OnPostBookAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            return await MakeAsync(
                async () => Booked(await times.BookAsync(
                    new TimeInput { Id = ChosenId, ProjectId = ProjectId ?? Guid.Empty, WorkDate = WorkDate, Hours = Hours ?? 0m, Description = Description, Billable = Billable }, ct)),
                async id => await times.GetAsync(id, ct) is { } entry ? Booked(entry, again: true) : null);
        },
        RefusedAsync(ct));

    private RedirectResult Booked(TimeEntryDto entry, bool again = false)
    {
        Flash(Text.T(again ? "projects.Flash.BookedBefore" : "projects.Flash.Booked", ProjectView.Hours(entry.Hours), entry.ProjectName));
        return Redirect(ProjectView.Week(entry.WorkDate));
    }

    /// <summary>Starts the stopwatch.</summary>
    public Task<IActionResult> OnPostStartAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            await timer.StartAsync(new TimerInput(ProjectId ?? Guid.Empty, Description, Billable), ct);
            return Redirect(ProjectsModule.TimesPage);
        },
        RefusedAsync(ct));

    /// <summary>Stops the stopwatch and books its hours.</summary>
    public Task<IActionResult> OnPostStopAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var booked = await timer.StopAsync(ct);
            Flash(Text.T("projects.Flash.Booked", ProjectView.Hours(booked.Sum(t => t.Hours)), booked[0].ProjectName));
            return Redirect(ProjectView.Week(booked[^1].WorkDate));
        },
        BackTo(ProjectsModule.TimesPage));

    /// <summary>Throws away what the stopwatch counted.</summary>
    public Task<IActionResult> OnPostDiscardAsync(CancellationToken ct) => DoAsync(() => timer.DiscardAsync(ct), Text.T("projects.Flash.Discarded"), ProjectsModule.TimesPage);

    private Func<BizException, Task<IActionResult>> RefusedAsync(CancellationToken ct) => ex =>
    {
        AddError(ex.Field, Said(ex));
        return ShowAsync(ct);
    };

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Today = await times.TodayAsync(ct);
        if (times.IsPerson)
        {
            Shown = await times.WeekAsync(Week ?? Today, null, ct);
            Timer = await timer.GetAsync(ct);
        }

        Projects = await ProjectChoices.OfAsync(times, ProjectId, ct);
        if (HttpMethods.IsGet(Request.Method) && Timer is { IsForgotten: true } forgotten)
        {
            // only the hours are missing: when it started stands above the form
            ProjectId = Projects.Any(p => p.Value == forgotten.ProjectId.ToString("D")) ? forgotten.ProjectId : null;
            (WorkDate, Description, Billable) = (forgotten.Day, forgotten.Description, forgotten.Billable);
        }

        WorkDate ??= Week is { } week && Shown is { } shown && (Today < shown.Monday || Today > shown.Monday.AddDays(6)) ? week : Today;
        NewKey();
        return Page();
    }
}
