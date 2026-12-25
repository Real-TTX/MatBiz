using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Numbers;
using MatBiz.Projects.Data;
using MatBiz.Projects.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Projects.Business;

/// <summary>
/// The projects of the company (E-05) for pages and API alike: the list, one project with its sums and milestones, making, changing and deleting. Whoever may read
/// projects sees the sums of the hours; what a project costs and brings only who may write or bill them.
/// </summary>
public sealed class ProjectService
{
    /// <summary>The most milestones of a project.</summary>
    public const int MaxMilestones = 200;

    private readonly ProjectScope _scope;
    private readonly INumbers _numbers;
    private readonly ICustomFields _fields;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal ProjectService(ProjectScope scope, INumbers numbers, ICustomFields fields)
    {
        _scope = scope;
        _numbers = numbers;
        _fields = fields;
    }

    private ProjectsDbContext Db => _scope.Db;

    /// <summary>Whether the one who acts sees what projects cost and bring.</summary>
    public bool SeesMoney => _scope.SeesMoney;

    /// <summary>The price of an hour of projects without their own; null for none, and for who does not see money.</summary>
    public decimal? DefaultRate => _scope.SeesMoney ? _scope.DefaultRate : null;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers, in the language of the one who acts; <paramref name="request"/> may name a customer.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(ListRequest? request = null, CancellationToken ct = default)
    {
        (Guid, string)? contact = null;
        if (request?.Filters.GetValueOrDefault(ProjectList.ContactFilter) is { } value && Guid.TryParse(value, out var id) && _scope.Actor.Has(ProjectScope.ReadContacts)
            && await _scope.Contacts.FindAsync(id, ct) is { } found)
        {
            contact = (id, found.Name);
        }

        return ProjectList.Definition(await SpecAsync(null, ct), _scope.Actor.Language, contact);
    }

    /// <summary>One page of the projects.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<ProjectDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(ProjectsModule.Read);
        var spec = await SpecAsync(request.Filters.GetValueOrDefault(ProjectList.ContactFilter), ct);
        var page = await ListRunner.RunAsync(Db.Project.AsNoTracking(), request, spec, p => p, ct);
        return new PageResult<ProjectDto>(await ToDtosAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    private async Task<ListSpec<Project>> SpecAsync(string? contact, CancellationToken ct)
    {
        var spec = ProjectList.Spec(Db, contact, _scope.SeesMoney, _scope.DefaultRate);
        return _scope.Actor.CompanyId is null
            ? spec
            : spec.WithCustomFields(ProjectsNames.ProjectRecord, p => p.CustomValues, await _fields.FiltersAsync(ProjectsNames.ProjectRecord, ct));
    }

    /// <summary>A project with its milestones and custom fields; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<ProjectDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(ProjectsModule.Read);
        var project = await Db.Project.AsNoTracking().FirstOrDefaultAsync(p => p.AppId == id, ct);
        if (project is null)
        {
            return null;
        }

        var milestones = await Db.Milestone.AsNoTracking().Where(m => m.ProjectId == project.Id)
            .OrderBy(m => m.DueDate == null).ThenBy(m => m.DueDate).ThenBy(m => m.Id)
            .Select(m => new MilestoneDto(m.AppId, m.Name, m.DueDate, m.DoneDate)).ToListAsync(ct);
        return (await ToDtosAsync([project], ct))[0] with { Milestones = milestones, CustomFields = CustomFieldJson.Element(project.CustomValues) };
    }

    /// <summary>What is open over all projects, or over those of <paramref name="contact"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<ProjectSummaryDto> SummaryAsync(Guid? contact = null, CancellationToken ct = default)
    {
        _scope.Demand(ProjectsModule.Read);
        var rows = await Db.Project.AsNoTracking()
            .Where(p => contact == null || p.ContactAppId == contact)
            .Select(p => new
            {
                Open = p.Status == ProjectStatus.Planned || p.Status == ProjectStatus.Active,
                p.BudgetHours,
                p.BudgetAmount,
                p.HourlyRate,
                Booked = Db.TimeEntry.Where(t => t.ProjectId == p.Id).Sum(t => (decimal?)t.Hours) ?? 0m,
                Billable = Db.TimeEntry.Where(t => t.ProjectId == p.Id && t.Billable).Sum(t => (decimal?)t.Hours) ?? 0m,
                Unbilled = Db.TimeEntry.Where(t => t.ProjectId == p.Id && t.Billable && t.BillingRunId == null).Sum(t => (decimal?)t.Hours) ?? 0m,
            })
            .Where(p => p.Open || p.Unbilled > 0m)
            .ToListAsync(ct);
        var (money, rate) = (_scope.SeesMoney, _scope.DefaultRate);
        return new ProjectSummaryDto(
            rows.Count(r => r.Open),
            rows.Sum(r => r.Unbilled),
            money ? rows.Sum(r => ProjectRules.Value(r.Unbilled, r.HourlyRate ?? rate) ?? 0m) : null,
            rows.Count(r => r.Open && (ProjectRules.IsOver(r.Booked, r.BudgetHours) || (money && ProjectRules.IsOver(ProjectRules.Value(r.Billable, r.HourlyRate ?? rate), r.BudgetAmount)))));
    }

    private async Task<List<ProjectDto>> ToDtosAsync(IReadOnlyList<Project> projects, CancellationToken ct)
    {
        var ids = projects.Select(p => p.Id).ToList();
        var sums = await ProjectScope.SumsAsync(Db, ids, ct);
        var milestones = (await Db.Milestone.AsNoTracking().Where(m => ids.Contains(m.ProjectId)).GroupBy(m => m.ProjectId)
            .Select(g => new { g.Key, All = g.Count(), Done = g.Count(m => m.DoneDate != null) }).ToListAsync(ct)).ToDictionary(g => g.Key);
        var names = await _scope.NamesAsync(projects.Where(p => p.ManagerId is not null).Select(p => p.ManagerId!.Value), ct);
        var money = _scope.SeesMoney;
        return
        [
            .. projects.Select(p =>
            {
                var sum = sums.GetValueOrDefault(p.Id) ?? new ProjectScope.Sums(0m, 0m, 0m);
                var rate = _scope.RateOf(p);
                var value = ProjectRules.Value(sum.Billable, rate);
                return new ProjectDto
                {
                    Id = p.AppId,
                    Revision = p.Revision,
                    Number = p.Number,
                    Name = p.Name,
                    Status = p.Status,
                    TakesHours = ProjectRules.TakesHours(p.Status),
                    ContactId = p.ContactAppId,
                    ContactName = p.ContactName,
                    ManagerId = p.ManagerId,
                    ManagerName = p.ManagerId is { } manager ? names.GetValueOrDefault(manager) : null,
                    StartDate = p.StartDate,
                    EndDate = p.EndDate,
                    Description = p.Description,
                    BudgetHours = p.BudgetHours,
                    BudgetAmount = money ? p.BudgetAmount : null,
                    HourlyRate = money ? p.HourlyRate : null,
                    Rate = money ? rate : null,
                    ItemId = p.ItemAppId,
                    BookedHours = sum.Booked,
                    BillableHours = sum.Billable,
                    UnbilledHours = sum.Unbilled,
                    UsedPercent = ProjectRules.UsedPercent(sum.Booked, p.BudgetHours),
                    Value = money ? value : null,
                    UnbilledValue = money ? ProjectRules.Value(sum.Unbilled, rate) : null,
                    AmountPercent = money ? ProjectRules.UsedPercent(value, p.BudgetAmount) : null,
                    IsOverBudget = ProjectRules.IsOver(sum.Booked, p.BudgetHours) || (money && ProjectRules.IsOver(value, p.BudgetAmount)),
                    MilestoneCount = milestones.GetValueOrDefault(p.Id)?.All ?? 0,
                    MilestonesDone = milestones.GetValueOrDefault(p.Id)?.Done ?? 0,
                    Created = p.CreateDate,
                    Updated = p.UpdateDate,
                };
            }),
        ];
    }

    // ------------------------------------------------------------------------------------------------------------- writing

    /// <summary>Makes a project with the next number, or changes the one with <paramref name="id"/>.</summary>
    /// <param name="input">What makes it.</param>
    /// <param name="id">The project; null for a new one.</param>
    /// <param name="custom">The custom fields of a form (key to texts); null takes <see cref="ProjectInput.CustomFields"/>.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>, <c>too_long</c>, <c>out_of_range</c>, <c>end_before_start</c>, <c>not_member</c>,
    /// <c>contact_not_found</c>, <c>item_not_found</c>, <c>id_taken</c>; custom fields: <see cref="ProjectFieldsException"/>.
    /// </exception>
    public async Task<ProjectDto> SaveAsync(ProjectInput input, Guid? id = null, IReadOnlyDictionary<string, string[]>? custom = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(ProjectsModule.Read, ProjectsModule.Write);
        Db.ChangeTracker.Clear();
        Guid saved;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var project = id is { } known
                ? await ProjectScope.HoldAsync(Db, known, ct)
                : new Project { AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7() };
            Db.ExpectRevision(project, input.Revision);
            var (was, budget) = (project.Status, (project.BudgetHours, project.BudgetAmount, project.HourlyRate));
            await ApplyAsync(project, input, custom, ct);
            if (id is null)
            {
                project.Number = await _numbers.NextAsync(Db, ProjectsModule.NumberRange, await _scope.TodayAsync(ct), ct);
                Db.Add(project);
            }

            if (Db.ChangeTracker.HasChanges())
            {
                Db.Publish(
                    id is null ? ProjectsEvents.Created : project.Status == ProjectStatus.Completed && was != ProjectStatus.Completed ? ProjectsEvents.Completed : ProjectsEvents.Updated,
                    1,
                    await EventOfAsync(project, ct));
                await Db.SaveChangesAsync(ct);
                if (id is not null && budget != (project.BudgetHours, project.BudgetAmount, project.HourlyRate))
                {
                    await _scope.WarnAsync(Db, project, budgetChanged: true, ct);
                    await Db.SaveChangesAsync(ct);
                }
            }

            await transaction.CommitAsync(ct);
            saved = project.AppId;
        }

        return await GetAsync(saved, ct) ?? throw ProjectScope.NotFound();
    }

    /// <summary>Deletes a project nobody booked hours on; its milestones and the stopwatches on it go with it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>project_has_hours</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(ProjectsModule.Write);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var project = await ProjectScope.HoldAsync(Db, id, ct);
        Db.ExpectRevision(project, revision);
        if (await Db.TimeEntry.AnyAsync(t => t.ProjectId == project.Id, ct) || await Db.BillingRun.AnyAsync(r => r.ProjectId == project.Id && r.Status != BillingRunStatus.Discarded, ct))
        {
            throw new BizException("project_has_hours", "projects.Error.HasHours");
        }

        foreach (var milestone in await Db.Milestone.Where(m => m.ProjectId == project.Id).ToListAsync(ct))
        {
            milestone.UpdateState = UpdateState.Deleted;
        }

        foreach (var timer in await Db.RunningTimer.Where(t => t.ProjectId == project.Id).ToListAsync(ct))
        {
            timer.UpdateState = UpdateState.Deleted;
        }

        // the state itself, not Remove: EF would cut the children off from a project it takes for gone
        project.UpdateState = UpdateState.Deleted;
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task ApplyAsync(Project project, ProjectInput input, IReadOnlyDictionary<string, string[]>? custom, CancellationToken ct)
    {
        var name = ProjectScope.Clean(input.Name, Project.NameLength, nameof(input.Name)) ?? throw ProjectScope.At(nameof(input.Name), "required", "projects.Error.NameRequired");
        var description = ProjectScope.Clean(input.Description, Project.TextLength, nameof(input.Description));
        if (!Enum.IsDefined(input.Status))
        {
            throw ProjectScope.At(nameof(input.Status), "invalid", "projects.Error.Status");
        }

        if (input.StartDate is { } start && input.EndDate is { } end && end < start)
        {
            throw ProjectScope.At(nameof(input.EndDate), "end_before_start", "projects.Error.EndBeforeStart");
        }

        var hours = Amount(input.BudgetHours, Project.MaxHours, nameof(input.BudgetHours), "projects.Error.BudgetHours");
        var amount = Amount(input.BudgetAmount, Project.MaxAmount, nameof(input.BudgetAmount), "projects.Error.BudgetAmount");
        if (input.HourlyRate is 0m)
        {
            // empty is the price of the settings, so nothing at all would be billed at it
            throw ProjectScope.At(nameof(input.HourlyRate), "out_of_range", "projects.Error.HourlyRateZero");
        }

        var rate = Amount(input.HourlyRate, Project.MaxHours, nameof(input.HourlyRate), "projects.Error.HourlyRate");
        if (input.ManagerId is { } manager && manager != project.ManagerId && (await _scope.People.FindAsync([manager], ct)).Count == 0)
        {
            throw ProjectScope.At(nameof(input.ManagerId), "not_member", "projects.Error.NotMember");
        }

        // what the module that has it does not know any more stays as it was, until somebody chooses another one
        if (input.ContactId is not { } contact)
        {
            (project.ContactAppId, project.ContactName) = (null, null);
        }
        else if (contact != project.ContactAppId)
        {
            _scope.Actor.Demand(ProjectScope.ReadContacts);
            var customer = await _scope.Contacts.FindAsync(contact, ct) ?? throw ProjectScope.At(nameof(input.ContactId), "contact_not_found", "projects.Error.ContactNotFound");
            (project.ContactAppId, project.ContactName) = (contact, customer.Name);
        }
        else if (await _scope.Contacts.FindAsync(contact, ct) is { } same)
        {
            project.ContactName = same.Name;
        }

        if (input.ItemId is { } item && item != project.ItemAppId && await _scope.Items.FindAsync(item, ct) is not { Kind: ItemKind.Service })
        {
            throw ProjectScope.At(nameof(input.ItemId), "item_not_found", "projects.Error.ItemNotFound");
        }

        var values = await _fields.ValidateAsync(ProjectsNames.ProjectRecord, custom ?? CustomFieldJson.Read(input.CustomFields), project.CustomValues, ct);
        if (!values.Succeeded)
        {
            throw new ProjectFieldsException(values.Errors);
        }

        project.Name = name;
        project.Description = description;
        project.Status = input.Status;
        project.ManagerId = input.ManagerId;
        project.StartDate = input.StartDate;
        project.EndDate = input.EndDate;
        project.BudgetHours = hours;
        project.BudgetAmount = amount;
        project.HourlyRate = rate;
        project.ItemAppId = input.ItemId;
        project.CustomValues = values.Json;
    }

    /// <summary>An amount that may be left empty: not negative, at most two decimals. Nothing at all is no budget.</summary>
    private static decimal? Amount(decimal? value, decimal most, string field, string textKey) =>
        value is < 0m || value > most || (value is { } given && decimal.Round(given, 2) != given) ? throw ProjectScope.At(field, "out_of_range", textKey) : value is 0m ? null : value;

    private async Task<ProjectEvent> EventOfAsync(Project project, CancellationToken ct) => new()
    {
        Id = project.AppId,
        Number = project.Number,
        Name = project.Name,
        Status = project.Status,
        ContactId = project.ContactAppId,
        ContactName = project.ContactName,
        BudgetHours = project.BudgetHours,
        BookedHours = project.Id == 0 ? 0m : (await ProjectScope.SumsAsync(Db, [project.Id], ct)).GetValueOrDefault(project.Id)?.Booked ?? 0m,
    };

    // ------------------------------------------------------------------------------------------------------------- milestones

    /// <summary>Adds a milestone; one with an id the project has already is not added again.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>required</c>, <c>too_long</c>, <c>too_many</c>, <c>id_taken</c>.</exception>
    public Task<ProjectDto> AddMilestoneAsync(Guid projectId, MilestoneInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return WithMilestonesAsync(projectId, async project =>
        {
            var id = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7();
            if (await Db.Milestone.AnyAsync(m => m.ProjectId == project.Id && m.AppId == id, ct))
            {
                return;
            }

            var name = ProjectScope.Clean(input.Name, Project.NameLength, nameof(input.Name)) ?? throw ProjectScope.At(nameof(input.Name), "required", "projects.Error.MilestoneName");
            if (await Db.Milestone.CountAsync(m => m.ProjectId == project.Id, ct) >= MaxMilestones)
            {
                throw new BizException("too_many", "projects.Error.TooManyMilestones", MaxMilestones);
            }

            Db.Add(new Milestone { AppId = id, Project = project, Name = name, DueDate = input.DueDate });
        }, ct);
    }

    /// <summary>Marks a milestone as reached today, or as open again.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public Task<ProjectDto> ToggleMilestoneAsync(Guid projectId, Guid milestoneId, CancellationToken ct = default) => WithMilestonesAsync(projectId, async project =>
    {
        var milestone = await MilestoneAsync(project, milestoneId, ct);
        milestone.DoneDate = milestone.DoneDate is null ? await _scope.TodayAsync(ct) : null;
    }, ct);

    /// <summary>Removes a milestone.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public Task<ProjectDto> RemoveMilestoneAsync(Guid projectId, Guid milestoneId, CancellationToken ct = default) =>
        WithMilestonesAsync(projectId, async project => (await MilestoneAsync(project, milestoneId, ct)).UpdateState = UpdateState.Deleted, ct);

    private async Task<Milestone> MilestoneAsync(Project project, Guid id, CancellationToken ct)
    {
        var milestone = await Db.Milestone.FirstOrDefaultAsync(m => m.AppId == id && m.ProjectId == project.Id, ct) ?? throw ProjectScope.NotFound();
        milestone.Project = project;
        return milestone;
    }

    private async Task<ProjectDto> WithMilestonesAsync(Guid projectId, Func<Project, Task> change, CancellationToken ct)
    {
        _scope.Demand(ProjectsModule.Read, ProjectsModule.Write);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await change(await ProjectScope.HoldAsync(Db, projectId, ct));
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await GetAsync(projectId, ct) ?? throw ProjectScope.NotFound();
    }
}

/// <summary>The custom fields of a project said no: every error by the key of its field (<c>cf.&lt;key&gt;</c> in a form).</summary>
public sealed class ProjectFieldsException : BizException
{
    /// <summary>The errors by the key of the field; the first one is the exception's own code, text and field.</summary>
    public ProjectFieldsException(IReadOnlyDictionary<string, CustomFieldError> errors)
        : base("invalid", First(errors).Value.TextKey, [.. First(errors).Value.Args])
    {
        Errors = errors;
        Field = "cf." + First(errors).Key;
    }

    /// <summary>The errors by the key of the field.</summary>
    public IReadOnlyDictionary<string, CustomFieldError> Errors { get; }

    private static KeyValuePair<string, CustomFieldError> First(IReadOnlyDictionary<string, CustomFieldError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return errors.First();
    }
}
