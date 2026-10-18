using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Modules.Projects.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Projects.Services;

public sealed record ProjectInput
{
    public string Name { get; init; } = "";

    public ProjectStatus Status { get; init; } = ProjectStatus.Planned;

    public long? CustomerId { get; init; }

    public string? CustomerName { get; init; }

    public long? ManagerUserId { get; init; }

    public DateOnly? StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    public decimal? BudgetHours { get; init; }

    public decimal? BudgetAmount { get; init; }

    public decimal? HourlyRate { get; init; }

    public string? Description { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

public sealed record TimeInput(long ProjectId, DateOnly? WorkDate, decimal Hours, string? Description, bool Billable = true);

public sealed record ProjectEventPayload(long Id, string Number, string Name, string Status, long? CustomerId, string? CustomerName, decimal? BudgetHours, decimal BookedHours);

public sealed record TimeEventPayload(long Id, long ProjectId, string ProjectNumber, long UserId, string WorkDate, decimal Hours, bool Billable, string? Description);

/// <summary>How far a project is: hours booked against the budget, milestones done, the value of the hours.</summary>
public sealed record Progress(decimal BookedHours, decimal BillableHours, decimal? BudgetHours, int MilestonesDone, int Milestones, decimal? Value)
{
    /// <summary>Percent of the hour budget used (null without a budget).</summary>
    public decimal? Used => BudgetHours is > 0 ? Math.Round(BookedHours / BudgetHours.Value * 100m, 0) : null;
}

public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The rules of projects: numbering, dates in order, budgets not negative, the manager works in the tenant; hours only on active projects (or
/// planned ones), at most 24 a day per person, booked by the person themself; a completed project takes no more hours.
/// </summary>
public sealed class ProjectService(ProjectsDbContext db, IPlatformContext platform, IUserDirectory users, ISettings settings, TimeProvider clock, ICustomFields customFields)
{
    public DateOnly Today => Fmt.Today(clock);

    public string Currency => settings.Get("products", "currency") ?? "EUR";

    public IQueryable<Project> Query() => db.Project.AsNoTracking();

    public Task<Project?> FindAsync(long id, CancellationToken ct = default)
        => db.Project.Include(p => p.Milestones.OrderBy(m => m.DueDate)).Include(p => p.TimeEntries.OrderByDescending(t => t.WorkDate)).FirstOrDefaultAsync(p => p.Id == id, ct);

    public static Progress ProgressOf(Project p)
        => new(p.TimeEntries.Sum(t => t.Hours), p.TimeEntries.Where(t => t.Billable).Sum(t => t.Hours), p.BudgetHours, p.Milestones.Count(m => m.DoneDate is not null),
            p.Milestones.Count, p.HourlyRate is { } rate ? Math.Round(p.TimeEntries.Where(t => t.Billable).Sum(t => t.Hours) * rate, 2) : null);

    public static bool TakesHours(Project p) => p.Status is ProjectStatus.Active or ProjectStatus.Planned;

    public async Task<ChangeResult<Project>> SaveAsync(long? id, ProjectInput input, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 200)
        {
            errors[nameof(ProjectInput.Name)] = "Bitte gib einen Namen ein (höchstens 200 Zeichen).";
        }

        if (input.StartDate is { } start && input.EndDate is { } end && end < start)
        {
            errors[nameof(ProjectInput.EndDate)] = "Das Ende liegt vor dem Beginn.";
        }

        if (input.BudgetHours is < 0 || input.BudgetAmount is < 0 || input.HourlyRate is < 0)
        {
            errors[nameof(ProjectInput.BudgetHours)] = "Budget und Stundensatz können nicht negativ sein.";
        }

        if (input.ManagerUserId is { } manager && (await users.MembersAsync(ct)).All(m => m.Id != manager))
        {
            errors[nameof(ProjectInput.ManagerUserId)] = "Diese Person arbeitet nicht in diesem Mandanten.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<Project>.Fail(errors);
        }

        var project = id is { } existing ? await db.Project.Include(p => p.TimeEntries).FirstOrDefaultAsync(p => p.Id == existing, ct) : new Project { Number = await NextNumberAsync(ct) };
        if (project is null)
        {
            return ChangeResult<Project>.Fail(string.Empty, "Das Projekt gibt es nicht (mehr).");
        }

        var completed = project.Status != ProjectStatus.Completed && input.Status == ProjectStatus.Completed;
        project.Name = input.Name.Trim();
        project.Status = input.Status;
        project.CustomerId = input.CustomerId;
        project.CustomerName = string.IsNullOrWhiteSpace(input.CustomerName) ? null : input.CustomerName.Trim();
        project.ManagerUserId = input.ManagerUserId;
        project.StartDate = input.StartDate;
        project.EndDate = input.EndDate;
        project.BudgetHours = input.BudgetHours;
        project.BudgetAmount = input.BudgetAmount;
        project.HourlyRate = input.HourlyRate;
        project.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        var custom = await customFields.ValidateAsync(ProjectsModule.Records.Project, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), project.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Project>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        project.CustomValues = custom.Json;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (id is null)
        {
            db.Project.Add(project);
        }

        await db.SaveChangesAsync(ct);
        db.Publish(id is null ? ProjectsModule.Events.ProjectCreated : completed ? ProjectsModule.Events.ProjectCompleted : ProjectsModule.Events.ProjectUpdated, 1, Payload(project));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<Project>.Ok(project);
    }

    public async Task<string?> AddMilestoneAsync(long projectId, string? name, DateOnly? due, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            return "Bitte gib dem Meilenstein einen Namen (höchstens 200 Zeichen).";
        }

        if (!await db.Project.AnyAsync(p => p.Id == projectId, ct))
        {
            return "Das Projekt gibt es nicht (mehr).";
        }

        db.Milestone.Add(new Milestone { ProjectId = projectId, Name = name.Trim(), DueDate = due });
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task ToggleMilestoneAsync(long projectId, long milestoneId, CancellationToken ct = default)
    {
        if (await db.Milestone.FirstOrDefaultAsync(m => m.Id == milestoneId && m.ProjectId == projectId, ct) is { } milestone)
        {
            milestone.DoneDate = milestone.DoneDate is null ? clock.GetUtcNow().UtcDateTime : null;
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>Books hours of the signed-in person on a project.</summary>
    public async Task<ChangeResult<TimeEntry>> BookAsync(TimeInput input, CancellationToken ct = default)
    {
        if (platform.UserId is not { } me)
        {
            return ChangeResult<TimeEntry>.Fail(string.Empty, "Zeiten bucht eine Person, kein API-Schlüssel.");
        }

        var project = await db.Project.AsNoTracking().FirstOrDefaultAsync(p => p.Id == input.ProjectId, ct);
        if (project is null)
        {
            return ChangeResult<TimeEntry>.Fail(nameof(TimeInput.ProjectId), "Bitte wähle ein Projekt.");
        }

        if (!TakesHours(project))
        {
            return ChangeResult<TimeEntry>.Fail(nameof(TimeInput.ProjectId), "Auf dieses Projekt wird nicht mehr gebucht.");
        }

        var date = input.WorkDate ?? Today;
        if (input.Hours is <= 0 or > 24 || input.Hours * 4 != decimal.Truncate(input.Hours * 4))
        {
            return ChangeResult<TimeEntry>.Fail(nameof(TimeInput.Hours), "Stunden in Viertelstunden, mehr als 0 und höchstens 24.");
        }

        if (date > Today.AddDays(7))
        {
            return ChangeResult<TimeEntry>.Fail(nameof(TimeInput.WorkDate), "Zeiten werden nicht weit im Voraus gebucht.");
        }

        var day = await db.TimeEntry.Where(t => t.UserId == me && t.WorkDate == date).SumAsync(t => (decimal?)t.Hours, ct) ?? 0;
        if (day + input.Hours > 24)
        {
            return ChangeResult<TimeEntry>.Fail(nameof(TimeInput.Hours), $"An diesem Tag sind schon {Fmt.Number(day)} Stunden gebucht.");
        }

        var entry = new TimeEntry
        {
            ProjectId = project.Id, UserId = me, WorkDate = date, Hours = input.Hours, Billable = input.Billable,
            Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim() is { Length: > 500 } d ? d[..500] : input.Description.Trim(),
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.TimeEntry.Add(entry);
        await db.SaveChangesAsync(ct);
        db.Publish(ProjectsModule.Events.TimeBooked, 1, new TimeEventPayload(entry.Id, project.Id, project.Number, me, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), entry.Hours, entry.Billable, entry.Description));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<TimeEntry>.Ok(entry);
    }

    /// <summary>Removes an entry of the signed-in person (somebody else's only with the right to change projects).</summary>
    public async Task<string?> RemoveTimeAsync(long entryId, CancellationToken ct = default)
    {
        var entry = await db.TimeEntry.FirstOrDefaultAsync(t => t.Id == entryId, ct);
        if (entry is null)
        {
            return "Den Eintrag gibt es nicht (mehr).";
        }

        if (entry.UserId != platform.UserId && !platform.Has(ProjectsModule.Permissions.Write))
        {
            return "Nur eigene Zeiten können entfernt werden.";
        }

        db.TimeEntry.Remove(entry);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public static ProjectEventPayload Payload(Project p)
        => new(p.Id, p.Number, p.Name, p.Status.ToString(), p.CustomerId, p.CustomerName, p.BudgetHours, p.TimeEntries.Sum(t => t.Hours));

    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO projects."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, 'project', 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE projects."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = 'project'
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant).ToListAsync(ct);
        return "P-" + values.Single().ToString(CultureInfo.InvariantCulture).PadLeft(5, '0');
    }
}

public static class Labels
{
    public static string Of(ProjectStatus status) => status switch
    {
        ProjectStatus.Planned => "Geplant",
        ProjectStatus.Active => "Läuft",
        ProjectStatus.OnHold => "Pausiert",
        ProjectStatus.Completed => "Abgeschlossen",
        _ => "Abgebrochen",
    };

    public static string Tone(ProjectStatus status) => status switch
    {
        ProjectStatus.Planned => "plain",
        ProjectStatus.Active => "info",
        ProjectStatus.OnHold => "warn",
        ProjectStatus.Completed => "ok",
        _ => "error",
    };
}

/// <summary>The tile of the dashboard: running projects and the hours of the signed-in person this week.</summary>
public sealed class ProjectTile(ProjectsDbContext db, IPlatformContext platform, TimeProvider clock) : IDashboardTile
{
    public string? Permission => ProjectsModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var today = Fmt.Today(clock);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var active = await db.Project.CountAsync(p => p.Status == ProjectStatus.Active, ct);
        var mine = await db.TimeEntry.Where(t => t.UserId == platform.UserId && t.WorkDate >= monday && t.WorkDate <= today).SumAsync(t => (decimal?)t.Hours, ct) ?? 0;
        return new DashboardTileValue("Laufende Projekte", Fmt.Integer(active), $"Diese Woche {Fmt.Number(mine)} h gebucht", "briefcase", "/projects?stand=laufend", Order: 18);
    }
}

public sealed class ProjectSearch(ProjectsDbContext db) : ISearchProvider
{
    public string Title => "Projekte";

    public string? Permission => ProjectsModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var like = SqlLike.Contains(text);
        var rows = await db.Project.AsNoTracking()
            .Where(p => EF.Functions.ILike(p.Name, like, "\\") || EF.Functions.ILike(p.Number, like, "\\") || (p.CustomerName != null && EF.Functions.ILike(p.CustomerName, like, "\\")))
            .OrderBy(p => p.Name).Take(max).Select(p => new { p.Id, p.Name, p.Number, p.CustomerName, p.Status }).ToListAsync(ct);
        return [.. rows.Select(p => new SearchHit(p.Name, $"{p.Number}{(p.CustomerName is null ? "" : " · " + p.CustomerName)} · {Labels.Of(p.Status)}", "/projects/Details?id=" + p.Id, "briefcase"))];
    }
}

/// <summary>All hours booked, with project and person.</summary>
public sealed class TimeExport(ProjectsDbContext db, IUserDirectory users) : IExportSource
{
    public string Type => "projects.times";

    public string Label => "Projektzeiten";

    public string ModuleId => ProjectsModule.ModuleId;

    public string Permission => ProjectsModule.Permissions.Export;

    public IReadOnlyList<string> Columns { get; } = ["Datum", "Projekt", "Projektname", "Person", "Stunden", "Abrechenbar", "Tätigkeit"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var rows = await db.TimeEntry.AsNoTracking().Include(t => t.Project).OrderBy(t => t.WorkDate).ThenBy(t => t.Id).ToListAsync(ct);
        var names = await users.NamesAsync(rows.Select(t => t.UserId), ct);
        var de = CultureInfo.GetCultureInfo("de-DE");
        foreach (var t in rows)
        {
            yield return [Fmt.Date(t.WorkDate), t.Project?.Number, t.Project?.Name, names.GetValueOrDefault(t.UserId), t.Hours.ToString("0.00", de), t.Billable ? "ja" : "nein", t.Description];
        }
    }
}
