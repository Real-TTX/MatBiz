using System.Globalization;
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

/// <summary>Books hours or changes an entry (<c>/projects/Times/Edit</c>, <c>?id=</c> or <c>?project=</c>); <c>?origin=</c> says where it goes back to.</summary>
[RequireRight(ProjectsModule.Book, ProjectsModule.Write)]
public sealed class EditModel(TimeService times, IBizHost host) : ProjectPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The project of a new entry.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Project { get; set; }

    /// <summary>Where the form goes back to: <see cref="ProjectView.FromProject"/>, <see cref="ProjectView.FromAll"/> or one's own week.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Origin { get; set; }

    [BindProperty]
    public Guid? ProjectId { get; set; }

    /// <summary>Whose hours they are, for who may book for others.</summary>
    [BindProperty]
    public long? Person { get; set; }

    [BindProperty]
    public DateOnly? WorkDate { get; set; }

    [BindProperty]
    public decimal? Hours { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public bool Billable { get; set; } = true;

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The entry as it is stored; null for a new one.</summary>
    public TimeEntryDto? Stored { get; private set; }

    public IReadOnlyList<Choice> Projects { get; private set; } = [];

    /// <summary>The members of the company; empty for who books only their own hours.</summary>
    public IReadOnlyList<Choice> Persons { get; private set; } = [];

    /// <summary>The page the form goes back to.</summary>
    public string BackHref => Origin switch
    {
        ProjectView.FromAll => ProjectsModule.AllTimesPage,
        ProjectView.FromProject when (Stored?.ProjectId ?? Project) is { } project && Has(ProjectsModule.Read) => ProjectView.Details(project, DetailsModel.TimesTab),
        _ when !Has(ProjectsModule.Book) => ProjectsModule.AllTimesPage,
        _ => Stored is { } entry ? ProjectView.Week(entry.WorkDate) : ProjectsModule.TimesPage,
    };

    /// <summary>The way to this page: the project the form was opened from, everybody's hours, or one's own.</summary>
    public IReadOnlyList<(string Label, string? Href)> Crumbs { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is { } id)
            {
                if (await times.GetAsync(id, ct) is not { } t)
                {
                    return NotFound();
                }

                (ProjectId, Person, WorkDate, Hours, Description, Billable, Revision) = (t.ProjectId, t.PersonId, t.WorkDate, t.Hours, t.Description, t.Billable, t.Revision);
            }
            else
            {
                (ProjectId, Person, WorkDate) = (Project, PersonId, await times.TodayAsync(ct));
            }

            return await ShowAsync(ct);
        },
        BackTo(Has(ProjectsModule.Book) ? ProjectsModule.TimesPage : ProjectsModule.AllTimesPage));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            var input = new TimeInput
            {
                Id = ChosenId,
                Revision = Revision,
                ProjectId = ProjectId ?? Guid.Empty,
                WorkDate = WorkDate,
                Hours = Hours ?? 0m,
                Description = Description,
                Billable = Billable,
                PersonId = Person,
            };
            return Id is { } id
                ? Done(await times.UpdateAsync(id, input, ct), "projects.Flash.TimeSaved")
                : await MakeAsync(
                    async () => Done(await times.BookAsync(input, ct), "projects.Flash.Booked"),
                    async known => await times.GetAsync(known, ct) is { } entry ? Done(entry, "projects.Flash.BookedBefore") : null);
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field == nameof(TimeInput.PersonId) ? nameof(Person) : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    private RedirectResult Done(TimeEntryDto entry, string flash)
    {
        Stored = entry;
        Flash(Text.T(flash, ProjectView.Hours(entry.Hours), entry.ProjectName));
        return Redirect(BackHref);
    }

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is not { } id || await times.GetAsync(id, ct) is not { } entry)
            {
                return NotFound();
            }

            Stored = entry;
            await times.DeleteAsync(id, Revision, ct);
            Flash(Text.T("projects.Flash.TimeDeleted"));
            return Redirect(BackHref);
        },
        ex =>
        {
            AddError(null, Said(ex));
            return ShowAsync(ct);
        });

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Stored = Id is { } id ? await times.GetAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        Projects = await ProjectChoices.OfAsync(times, Stored?.ProjectId, ct, Stored is null ? null : Stored.ProjectNumber + " " + Stored.ProjectName);
        var persons = (await times.MembersAsync(ct)).Select(m => new Choice(m.PersonId.ToString(CultureInfo.InvariantCulture), m.Name)).ToList();
        if (persons.Count > 0 && Stored is { } entry && persons.All(p => p.Value != entry.PersonId.ToString(CultureInfo.InvariantCulture)))
        {
            // hours of somebody who is no member any more stay theirs
            persons.Add(new Choice(entry.PersonId.ToString(CultureInfo.InvariantCulture), entry.PersonName));
        }

        Persons = persons;
        Crumbs = Way();
        NewKey();
        return Page();
    }

    private List<(string Label, string? Href)> Way()
    {
        if (Origin == ProjectView.FromProject && Has(ProjectsModule.Read) && (Stored?.ProjectId ?? Project) is { } project)
        {
            var name = Stored?.ProjectName ?? Projects.FirstOrDefault(p => p.Value == project.ToString("D"))?.Label;
            return name is null ? [(Text.T("projects.Title"), ProjectsModule.Pages)] : [(Text.T("projects.Title"), ProjectsModule.Pages), (name, ProjectView.Details(project, DetailsModel.TimesTab))];
        }

        return Origin == ProjectView.FromAll || !Has(ProjectsModule.Book)
            ? [(Text.T("projects.Times.All"), ProjectsModule.AllTimesPage)]
            : [(Text.T("projects.MyTimes.Title"), ProjectsModule.TimesPage)];
    }
}
