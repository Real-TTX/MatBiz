using MatBiz.Contracts;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Home;
using MatBiz.Projects.Data;
using MatBiz.Projects.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Projects.Business;

/// <summary>
/// The stopwatch of a person (E-05): one per person and company, whatever is clicked at once. It keeps the moment it started, so it goes on without a page or a server; when it
/// stops, the time that really passed becomes hours on the days of the company it belongs to (<see cref="TimerRules"/>).
/// </summary>
public sealed class TimerService
{
    private readonly ProjectScope _scope;
    private readonly TimeService _times;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal TimerService(ProjectScope scope, TimeService times)
    {
        _scope = scope;
        _times = times;
    }

    private ProjectsDbContext Db => _scope.Db;

    /// <summary>The stopwatch of the one who acts; null when none runs.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<TimerDto?> GetAsync(CancellationToken ct = default)
    {
        _scope.Demand(ProjectsModule.Book);
        var me = _scope.Actor.PersonId ?? -1;
        if (await Db.RunningTimer.AsNoTracking().Include(t => t.Project).FirstOrDefaultAsync(t => t.PersonId == me, ct) is not { Project: { } project } timer)
        {
            return null;
        }

        var (start, now, zone) = (StartOf(timer), _scope.Now, await ZoneAsync(ct));
        return new TimerDto(
            project.AppId, project.Number, project.Name, start.UtcDateTime, TimerRules.Split(start, now, zone).Sum(d => d.Hours), timer.Description, timer.Billable, TimerRules.IsForgotten(start, now))
        {
            Day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime),
        };
    }

    /// <summary>Starts the stopwatch of the one who acts.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>no_person</c>, <c>not_found</c>, <c>project_closed</c>, <c>timer_running</c>, <c>too_long</c>.</exception>
    public async Task<TimerDto> StartAsync(TimerInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(ProjectsModule.Book);
        var me = _scope.Actor.PersonId ?? throw TimeService.NoPerson();
        var description = ProjectScope.Clean(input.Description, TimeEntry.DescriptionLength, nameof(input.Description));
        Db.ChangeTracker.Clear();
        try
        {
            await using var transaction = await Db.Database.BeginTransactionAsync(ct);
            var project = await _times.OpenAsync(input.ProjectId, ct);
            if (await Db.RunningTimer.AnyAsync(t => t.PersonId == me, ct))
            {
                throw Running();
            }

            Db.Add(new RunningTimer { AppId = Guid.CreateVersion7(), Project = project, PersonId = me, StartedDate = _scope.Now.UtcDateTime, Description = description, Billable = input.Billable });
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ProjectsDbContext.TimerIndex })
        {
            // a second click started it at the same moment
            throw Running();
        }

        return await GetAsync(ct) ?? throw NotRunning();
    }

    /// <summary>Stops the stopwatch and books what it counted: an entry for each day it ran on. When the hours are refused, it goes on.</summary>
    /// <exception cref="BizException"><c>timer_not_running</c>, <c>timer_forgotten</c>, and as <see cref="TimeService.BookAsync"/>.</exception>
    public async Task<IReadOnlyList<TimeEntryDto>> StopAsync(CancellationToken ct = default)
    {
        _scope.Demand(ProjectsModule.Book);
        var me = _scope.Actor.PersonId ?? throw TimeService.NoPerson();
        var name = (await _scope.NamesAsync([me], ct)).GetValueOrDefault(me) ?? _scope.Actor.DisplayName;
        var (today, zone) = (await _scope.TodayAsync(ct), await ZoneAsync(ct));
        var booked = new List<Guid>();
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            // two clicks wait here, and the second one finds none any more
            await Db.LockAllAsync<TimeEntry>(ct);
            var timer = await Db.RunningTimer.Include(t => t.Project).FirstOrDefaultAsync(t => t.PersonId == me, ct) ?? throw NotRunning();
            var (start, now) = (StartOf(timer), _scope.Now);
            if (TimerRules.IsForgotten(start, now))
            {
                throw new BizException("timer_forgotten", "projects.Error.TimerForgotten");
            }

            var project = await _times.OpenAsync(timer.Project!.AppId, ct);
            foreach (var (day, hours) in TimerRules.Split(start, now, zone))
            {
                booked.Add((await _times.AddAsync(project, me, name, day, hours, timer.Description, timer.Billable, today, null, ct)).AppId);
            }

            timer.UpdateState = UpdateState.Deleted;
            await Db.SaveChangesAsync(ct);
            await _scope.WarnAsync(Db, project, budgetChanged: false, ct);
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        var entries = new List<TimeEntryDto>();
        foreach (var id in booked)
        {
            entries.Add(await _times.GetAsync(id, ct) ?? throw NotRunning());
        }

        return entries;
    }

    /// <summary>Throws away what the stopwatch counted.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>timer_not_running</c>.</exception>
    public async Task DiscardAsync(CancellationToken ct = default)
    {
        _scope.Demand(ProjectsModule.Book);
        var me = _scope.Actor.PersonId ?? -1;
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await Db.LockAllAsync<TimeEntry>(ct);
        var timer = await Db.RunningTimer.FirstOrDefaultAsync(t => t.PersonId == me, ct) ?? throw NotRunning();
        timer.UpdateState = UpdateState.Deleted;
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static DateTimeOffset StartOf(RunningTimer timer) => new(DateTime.SpecifyKind(timer.StartedDate, DateTimeKind.Utc));

    /// <summary>The zone the days of the company go by.</summary>
    private async Task<TimeZoneInfo> ZoneAsync(CancellationToken ct) => HomeClock.Zone((await _scope.CompanyAsync(ct)).TimeZone);

    private static BizException Running() => new("timer_running", "projects.Error.TimerRunning");

    private static BizException NotRunning() => new("timer_not_running", "projects.Error.TimerNotRunning");
}
