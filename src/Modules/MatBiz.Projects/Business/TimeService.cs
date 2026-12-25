using System.Runtime.CompilerServices;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Lists;
using MatBiz.Projects.Data;
using MatBiz.Projects.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Projects.Business;

/// <summary>
/// The hours people work on projects (E-05). Everybody books their own with <see cref="ProjectsModule.Book"/>; the hours of others need <see cref="ProjectsModule.Write"/>, for reading and for writing, and
/// that right is enough for it. What
/// stands on an invoice or its draft is fixed. Two bookings of one day wait for each other, so nobody gets more than 24 hours into it; a booking and a run of billing
/// wait for each other at the project, so an hour is either on the invoice or open.
/// </summary>
public sealed class TimeService
{
    /// <summary>The most projects a list to choose from has.</summary>
    public const int MaxChoices = 500;

    private readonly ProjectScope _scope;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal TimeService(ProjectScope scope) => _scope = scope;

    private ProjectsDbContext Db => _scope.Db;

    /// <summary>Whether the one who acts sees the hours of others.</summary>
    public bool SeesEverybody => _scope.SeesEverybody;

    /// <summary>Whether the one who acts is a person with hours of their own.</summary>
    public bool IsPerson => _scope.Actor.PersonId is not null;

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct = default) => _scope.TodayAsync(ct);

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the one who acts may see: everybody's hours, or their own.</summary>
    private IQueryable<TimeEntry> Visible()
    {
        var me = _scope.Actor.PersonId ?? -1;
        var all = Db.TimeEntry.AsNoTracking();
        return _scope.SeesEverybody ? all : all.Where(t => t.PersonId == me);
    }

    /// <summary>What the list offers, in the language of the one who acts.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(ListRequest? request = null, CancellationToken ct = default) =>
        TimeList.Definition(await SpecAsync(request, ct), _scope.Actor.Language);

    /// <summary>One page of the hours.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<TimeEntryDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(ProjectsModule.Read);
        var page = await ListRunner.RunAsync(Visible().Include(t => t.Project).Include(t => t.BillingRun), request, await SpecAsync(request, ct), t => t, ct);
        return new PageResult<TimeEntryDto>(await ToDtosAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>The sum of the hours <paramref name="request"/> finds, over all its pages.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<decimal> SumAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(ProjectsModule.Read);
        var spec = await SpecAsync(request, ct);
        var query = Visible();
        if (request.Search?.Trim() is { Length: > 0 } text)
        {
            query = spec.Search!(query, text);
        }

        foreach (var filter in spec.Filters)
        {
            if (request.Filters.TryGetValue(filter.Name, out var value) && filter.Offers(value))
            {
                query = filter.Apply(query, value);
            }
        }

        return await query.SumAsync(t => t.Hours, ct);
    }

    /// <summary>Every entry <paramref name="request"/> finds, for the export.</summary>
    internal async IAsyncEnumerable<TimeEntryDto> ExportAsync(ListRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        _scope.Demand(ProjectsModule.Read);
        var names = _scope.SeesEverybody ? (await _scope.People.MembersAsync(ct)).ToDictionary(p => p.PersonId, p => p.Name) : [];
        var rows = ListRunner.AllAsync(Visible().Include(t => t.Project).Include(t => t.BillingRun), request, await SpecAsync(request, ct), t => t);
        await foreach (var row in rows.WithCancellation(ct))
        {
            yield return ToDto(row, names.GetValueOrDefault(row.PersonId));
        }
    }

    private async Task<ListSpec<TimeEntry>> SpecAsync(ListRequest? request, CancellationToken ct)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return TimeList.Spec(null, [], null, DateOnly.MinValue, _scope.Actor.Language);
        }

        var named = Guid.TryParse(request?.Filters.GetValueOrDefault(TimeList.ProjectFilter), out var id) ? id : Guid.Empty;
        var projects = await Db.Project.AsNoTracking().OrderByDescending(p => p.AppId == named).ThenByDescending(p => p.Number).Take(MaxChoices)
            .Select(p => new { p.AppId, p.Number, p.Name }).ToListAsync(ct);
        var persons = _scope.SeesEverybody ? await PersonsAsync(ct) : [];
        return TimeList.Spec(
            request, [.. projects.OrderByDescending(p => p.Number, StringComparer.Ordinal).Select(p => (p.AppId, p.Number + " " + p.Name))], _scope.SeesEverybody ? persons : null, await _scope.TodayAsync(ct), _scope.Actor.Language);
    }

    /// <summary>The members of the company, and those who are none any more but have hours.</summary>
    private async Task<List<(long Id, string Name)>> PersonsAsync(CancellationToken ct)
    {
        var members = (await _scope.People.MembersAsync(ct)).Select(p => (p.PersonId, p.Name)).ToList();
        var known = members.Select(m => m.PersonId).ToList();
        var former = await Db.TimeEntry.AsNoTracking().Where(t => !known.Contains(t.PersonId)).GroupBy(t => t.PersonId).Select(g => new { g.Key, Name = g.Max(t => t.PersonName) }).ToListAsync(ct);
        return [.. members, .. former.Select(f => (f.Key, f.Name ?? string.Empty))];
    }

    /// <summary>An entry; null when there is none the one who acts may see.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<TimeEntryDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        _scope.DemandAny(ProjectsModule.Read, ProjectsModule.Book, ProjectsModule.Write);
        var entry = await Visible().Include(t => t.Project).Include(t => t.BillingRun).FirstOrDefaultAsync(t => t.AppId == id, ct);
        return entry is null ? null : (await ToDtosAsync([entry], ct))[0];
    }

    /// <summary>The week <paramref name="day"/> is in, of the one who acts or of <paramref name="person"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c> (somebody else's), <c>no_company</c>, <c>no_person</c>.</exception>
    public async Task<TimeWeekDto> WeekAsync(DateOnly day, long? person = null, CancellationToken ct = default)
    {
        _scope.DemandAny(ProjectsModule.Read, ProjectsModule.Book, ProjectsModule.Write);
        var who = person ?? _scope.Actor.PersonId ?? throw NoPerson();
        if (who != _scope.Actor.PersonId)
        {
            _scope.Actor.Demand(ProjectsModule.Write);
        }

        // a year nobody can see: the week must not run out of the calendar
        day = day < ProjectRules.FirstDay ? ProjectRules.FirstDay : day > new DateOnly(9000, 1, 1) ? new DateOnly(9000, 1, 1) : day;
        var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        var sunday = monday.AddDays(6);
        var rows = await Db.TimeEntry.AsNoTracking().Include(t => t.Project).Include(t => t.BillingRun)
            .Where(t => t.PersonId == who && t.WorkDate >= monday && t.WorkDate <= sunday).OrderBy(t => t.Id).ToListAsync(ct);
        var entries = await ToDtosAsync(rows, ct);
        return new TimeWeekDto(
            who,
            monday,
            entries.Sum(e => e.Hours),
            [.. Enumerable.Range(0, 7).Select(monday.AddDays).Select(d => DayOf(d, [.. entries.Where(e => e.WorkDate == d)]))]);

        static TimeDayDto DayOf(DateOnly date, IReadOnlyList<TimeEntryDto> own) => new(date, own.Sum(e => e.Hours), own);
    }

    /// <summary>The projects hours can be booked on, those the person booked on last first; their customers only for who may read projects.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<ProjectChoiceDto>> ChoicesAsync(CancellationToken ct = default)
    {
        _scope.DemandAny(ProjectsModule.Read, ProjectsModule.Book, ProjectsModule.Write);
        var me = _scope.Actor.PersonId ?? -1;
        var reads = _scope.Actor.Has(ProjectsModule.Read) || _scope.Actor.Has(ProjectsModule.Write);
        return await Db.Project.AsNoTracking().Where(p => p.Status == ProjectStatus.Planned || p.Status == ProjectStatus.Active)
            .OrderByDescending(p => Db.TimeEntry.Where(t => t.ProjectId == p.Id && t.PersonId == me).Max(t => (DateOnly?)t.WorkDate) ?? DateOnly.MinValue).ThenByDescending(p => p.Number)
            .Take(MaxChoices).Select(p => new ProjectChoiceDto(p.AppId, p.Number, p.Name, reads ? p.ContactName : null)).ToListAsync(ct);
    }

    /// <summary>The people hours can be booked for: the members of the company with <see cref="ProjectsModule.Write"/>, else nobody.</summary>
    public async Task<IReadOnlyList<PersonRefDto>> MembersAsync(CancellationToken ct = default) =>
        _scope.SeesEverybody && _scope.Actor.CompanyId is not null ? await _scope.People.MembersAsync(ct) : [];

    private async Task<List<TimeEntryDto>> ToDtosAsync(IReadOnlyList<TimeEntry> entries, CancellationToken ct)
    {
        var names = await _scope.NamesAsync(entries.Select(e => e.PersonId), ct);
        return [.. entries.Select(e => ToDto(e, names.GetValueOrDefault(e.PersonId)))];
    }

    private TimeEntryDto ToDto(TimeEntry entry, string? name) => new()
    {
        Id = entry.AppId,
        Revision = entry.Revision,
        ProjectId = entry.Project?.AppId ?? Guid.Empty,
        ProjectNumber = entry.Project?.Number ?? string.Empty,
        ProjectName = entry.Project?.Name ?? string.Empty,
        PersonId = entry.PersonId,
        PersonName = name ?? entry.PersonName,
        WorkDate = entry.WorkDate,
        Hours = entry.Hours,
        Description = entry.Description,
        Billable = entry.Billable,
        State = entry.BillingRun is { } run ? run.Status == BillingRunStatus.Issued ? TimeEntryState.Billed : TimeEntryState.Drafted
            : entry.Billable ? TimeEntryState.Open : TimeEntryState.NotBillable,
        CanChange = entry.BillingRunId is null && (_scope.SeesEverybody || (entry.PersonId == _scope.Actor.PersonId && _scope.Actor.Has(ProjectsModule.Book))),
    };

    // ------------------------------------------------------------------------------------------------------------- writing

    /// <summary>Books hours for the one who acts, or for <see cref="TimeInput.PersonId"/>.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>no_person</c> (a key of another program that names nobody), <c>not_member</c>, <c>not_found</c>, <c>project_closed</c>, <c>invalid_hours</c>,
    /// <c>day_full</c>, <c>too_far_ahead</c>, <c>too_long_ago</c>, <c>too_long</c>, <c>id_taken</c>.
    /// </exception>
    public async Task<TimeEntryDto> BookAsync(TimeInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.DemandAny(ProjectsModule.Book, ProjectsModule.Write);
        var (person, name) = await PersonAsync(input.PersonId, ct);
        var description = ProjectScope.Clean(input.Description, TimeEntry.DescriptionLength, nameof(input.Description));
        var today = await _scope.TodayAsync(ct);
        Db.ChangeTracker.Clear();
        TimeEntry entry;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await Db.LockAllAsync<TimeEntry>(ct);
            if (input.Id is { } chosen && await Db.TimeEntry.AnyAsync(t => t.AppId == chosen, ct))
            {
                throw ProjectScope.Taken();
            }

            var project = await OpenAsync(input.ProjectId, ct);
            entry = await AddAsync(project, person, name, input.WorkDate ?? today, input.Hours, description, input.Billable, today, input.Id, ct);
            await Db.SaveChangesAsync(ct);
            await _scope.WarnAsync(Db, project, budgetChanged: false, ct);
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await GetAsync(entry.AppId, ct) ?? throw NotThere();
    }

    /// <summary>The project, held, that takes hours.</summary>
    /// <exception cref="BizException"><c>not_found</c>, <c>project_closed</c> (field <c>ProjectId</c>).</exception>
    internal async Task<Project> OpenAsync(Guid id, CancellationToken ct)
    {
        if (id == Guid.Empty)
        {
            throw ProjectScope.At(nameof(TimeInput.ProjectId), "required", "projects.Error.ProjectRequired");
        }

        var project = await ProjectScope.HoldAsync(Db, id, ct);
        return ProjectRules.TakesHours(project.Status) ? project : throw Closed(project);
    }

    /// <summary>Adds an entry; the caller holds the hours of the company and the project, and saves.</summary>
    internal async Task<TimeEntry> AddAsync(Project project, long person, string name, DateOnly day, decimal hours, string? description, bool billable, DateOnly today, Guid? id, CancellationToken ct)
    {
        await CheckAsync(person, day, hours, today, 0, ct);
        var entry = new TimeEntry
        {
            AppId = id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            Project = project,
            PersonId = person,
            PersonName = name.Length > TimeEntry.NameLength ? name[..TimeEntry.NameLength] : name,
            WorkDate = day,
            Hours = hours,
            Description = description,
            Billable = billable,
        };
        Db.Add(entry);
        Db.Publish(ProjectsEvents.TimeBooked, 1, new TimeEvent
        {
            Id = entry.AppId,
            ProjectId = project.AppId,
            ProjectNumber = project.Number,
            PersonId = person,
            WorkDate = day,
            Hours = hours,
            Billable = billable,
            Description = description,
        });
        return entry;
    }

    /// <summary>
    /// Changes an entry until it is billed: one's own, or anybody's with <see cref="ProjectsModule.Write"/>. On a project that takes no hours any more an entry can still
    /// be corrected, but gets no more hours.
    /// </summary>
    /// <exception cref="BizException">as <see cref="BookAsync"/>, and <c>conflict</c>, <c>time_billed</c>.</exception>
    public async Task<TimeEntryDto> UpdateAsync(Guid id, TimeInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.DemandAny(ProjectsModule.Book, ProjectsModule.Write);
        var description = ProjectScope.Clean(input.Description, TimeEntry.DescriptionLength, nameof(input.Description));
        var today = await _scope.TodayAsync(ct);
        await ChangeAsync(id, input.Revision, input.ProjectId == Guid.Empty ? null : input.ProjectId, async (entry, target) =>
        {
            var hours = input.Hours;
            if (!ProjectRules.TakesHours(target.Status) && (target.Id != entry.ProjectId || hours > entry.Hours))
            {
                throw Closed(target);
            }

            if (input.PersonId is { } person && person != entry.PersonId)
            {
                (entry.PersonId, entry.PersonName) = await PersonAsync(person, ct);
            }

            var day = input.WorkDate ?? entry.WorkDate;
            await CheckAsync(entry.PersonId, day, hours, today, entry.Id, ct);
            (entry.WorkDate, entry.Hours, entry.Description, entry.Billable) = (day, hours, description, input.Billable);
            (entry.Project, entry.ProjectId) = (target, target.Id);
            await Db.SaveChangesAsync(ct);
            await _scope.WarnAsync(Db, target, budgetChanged: false, ct);
        }, ct);
        return await GetAsync(id, ct) ?? throw NotThere();
    }

    /// <summary>Removes an entry until it is billed.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>time_billed</c>.</exception>
    public Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.DemandAny(ProjectsModule.Book, ProjectsModule.Write);
        return ChangeAsync(id, revision, null, (entry, _) =>
        {
            entry.UpdateState = UpdateState.Deleted;
            return Task.CompletedTask;
        }, ct);
    }

    /// <summary>
    /// Changes an entry while its day, its project and the project it moves to are held, always in the same order; a run of billing that came first has it, and the entry
    /// is fixed.
    /// </summary>
    private async Task ChangeAsync(Guid id, long? revision, Guid? target, Func<TimeEntry, Project, Task> change, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await Db.LockAllAsync<TimeEntry>(ct);
        var from = await Db.TimeEntry.AsNoTracking().Where(t => t.AppId == id).Select(t => new { t.Project!.AppId, t.ProjectId, t.PersonId }).FirstOrDefaultAsync(ct) ?? throw NotThere();
        if (from.PersonId != _scope.Actor.PersonId && !_scope.SeesEverybody)
        {
            // whoever may not see it does not learn that it is there
            throw NotThere();
        }

        var wanted = target ?? from.AppId;
        var held = new Dictionary<Guid, Project>();
        foreach (var project in await Db.Project.AsNoTracking().Where(p => p.AppId == from.AppId || p.AppId == wanted).OrderBy(p => p.Id).Select(p => p.AppId).ToListAsync(ct))
        {
            held[project] = await ProjectScope.HoldAsync(Db, project, ct);
        }

        var goal = held.GetValueOrDefault(wanted) ?? throw ProjectScope.At(nameof(TimeInput.ProjectId), "not_found", "projects.Error.NotFound");
        var entry = await Db.TimeEntry.FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw NotThere();
        if (entry.BillingRunId is not null)
        {
            // before the revision: billing raised it, and why it is fixed says more than that it changed
            throw new BizException("time_billed", "projects.Error.Billed");
        }

        Db.ExpectRevision(entry, revision);

        await change(entry, goal);
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task CheckAsync(long person, DateOnly day, decimal hours, DateOnly today, long entry, CancellationToken ct)
    {
        var others = await Db.TimeEntry.AsNoTracking().Where(t => t.PersonId == person && t.WorkDate == day && t.Id != entry).SumAsync(t => t.Hours, ct);
        if (ProjectRules.Check(hours, day, today, others) is not { } problem)
        {
            return;
        }

        throw problem switch
        {
            TimeProblem.DayFull => ProjectScope.At(nameof(TimeInput.Hours), "day_full", "projects.Error.DayFull", ProjectScope.Day(day, _scope.Actor.Language)),
            TimeProblem.TooFarAhead => ProjectScope.At(nameof(TimeInput.WorkDate), "too_far_ahead", "projects.Error.TooFarAhead", ProjectRules.DaysAhead),
            TimeProblem.TooLongAgo => ProjectScope.At(nameof(TimeInput.WorkDate), "too_long_ago", "projects.Error.TooLongAgo"),
            _ => ProjectScope.At(nameof(TimeInput.Hours), "invalid_hours", "projects.Error.Hours"),
        };
    }

    /// <summary>Whose hours they are: one's own without a name, somebody else's with <see cref="ProjectsModule.Write"/>.</summary>
    private async Task<(long Id, string Name)> PersonAsync(long? wanted, CancellationToken ct)
    {
        var person = wanted ?? _scope.Actor.PersonId ?? throw NoPerson();
        if (person != _scope.Actor.PersonId)
        {
            _scope.Actor.Demand(ProjectsModule.Write);
        }

        var name = (await _scope.NamesAsync([person], ct)).GetValueOrDefault(person);
        return person == _scope.Actor.PersonId
            ? (person, name ?? _scope.Actor.DisplayName)
            : (person, name ?? throw ProjectScope.At(nameof(TimeInput.PersonId), "not_member", "projects.Error.NotMember"));
    }

    internal static BizException NoPerson() => new("no_person", "projects.Error.NoPerson");

    private static BizException NotThere() => new("not_found", "projects.Error.TimeNotFound");

    private static BizException Closed(Project project) => ProjectScope.At(nameof(TimeInput.ProjectId), "project_closed", "projects.Error.Closed", project.Name);
}
