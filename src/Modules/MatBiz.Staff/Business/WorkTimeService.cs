using MatBiz.Contracts;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Settings;
using MatBiz.Staff.Data;
using MatBiz.Staff.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Staff.Business;

/// <summary>
/// The working time (E-13, port of generation 2's <c>ClockInAsync</c>, <c>ClockOutAsync</c> and <c>AddSessionAsync</c>): clocking in and out for
/// the account that acts (at most one open piece per person, held by a unique index; a piece forgotten from an earlier day ends at 23:59; without a
/// break the default break when the setting <c>staff.autoBreak</c> is on), entering one's own times afterwards, correcting anybody's with
/// <see cref="StaffModule.Manage"/>. The hours are those that really passed, also when the clocks were changed in between
/// (<see cref="StaffClock"/>). Every change stands with its old and new values in the history of the employee (K-14).
/// </summary>
public sealed class WorkTimeService
{
    /// <summary>Where a piece of working time forgotten from an earlier day ends.</summary>
    public static readonly TimeOnly EndOfDay = StaffClock.EndOfDay;

    private readonly StaffScope _scope;
    private readonly ISettingValues _settings;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal WorkTimeService(StaffScope scope, ISettingValues settings)
    {
        _scope = scope;
        _settings = settings;
    }

    private StaffDbContext Db => _scope.Db;

    /// <summary>Whether the account that acts is at work now, and since when.</summary>
    public async Task<ClockStateDto> StateAsync(CancellationToken ct = default)
    {
        if (await _scope.MeAsync(ct) is not { } me || !_scope.IsOwn(me.PersonId))
        {
            return new ClockStateDto(null, null, false, null, null, null, 0);
        }

        var open = await Db.WorkSession.AsNoTracking().FirstOrDefaultAsync(s => s.EmployeeId == me.Id && s.End == null, ct);
        if (open is null)
        {
            return new ClockStateDto(me.AppId, me.FullName, false, null, null, null, 0);
        }

        var (end, shift) = EndOf(open, await _scope.ClockAsync(ct));
        return new ClockStateDto(me.AppId, me.FullName, true, open.AppId, open.WorkDate, open.Start, SuggestedBreak(StaffRules.Minutes(open.Start, end, shift)));
    }

    /// <summary>Clocks the account that acts in, to the minute. A piece left open on an earlier day is ended at 23:59 first.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c> (without <see cref="StaffModule.Self"/>), <c>no_company</c>, <c>no_person</c> (a key of another program), <c>no_employee</c>,
    /// <c>not_employed</c> (after the exit), <c>already_in</c>.
    /// </exception>
    public async Task<ClockStateDto> ClockInAsync(CancellationToken ct = default)
    {
        var me = await ClockerAsync(ct);
        var clock = await _scope.ClockAsync(ct);
        var today = clock.Today;
        if (me.ExitDate is { } exit && exit < today)
        {
            throw new BizException("not_employed", "staff.Error.NotEmployed");
        }

        var open = await Db.WorkSession.FirstOrDefaultAsync(s => s.EmployeeId == me.Id && s.End == null, ct);
        if (open is not null)
        {
            if (open.WorkDate >= today)
            {
                throw AlreadyIn();
            }

            // the forgotten piece ends first, in a save of its own: the unique index of the open piece holds after every statement
            open.Employee = me;
            Close(open, clock, null);
            await Db.SaveChangesAsync(ct);
        }

        Db.WorkSession.Add(new WorkSession { EmployeeId = me.Id, Employee = me, WorkDate = today, Start = clock.Minute });
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: StaffDbContext.OpenSessionIndex })
        {
            // another call clocked the same person in at the same moment and won
            throw AlreadyIn();
        }

        return await StateAsync(ct);
    }

    /// <summary>
    /// Clocks the account that acts out, to the minute (a piece of an earlier day at 23:59). Without <paramref name="breakMinutes"/> the default
    /// break counts (with <c>staff.autoBreak</c>, else none); the break is never longer than the time.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>no_person</c>, <c>no_employee</c>, <c>not_in</c>, <c>out_of_range</c> (a negative break).</exception>
    public async Task<WorkSessionDto> ClockOutAsync(int? breakMinutes = null, CancellationToken ct = default)
    {
        if (breakMinutes is < 0)
        {
            throw new BizException("out_of_range", "staff.Error.Break") { Field = "breakMinutes" };
        }

        var me = await ClockerAsync(ct);
        var open = await Db.WorkSession.FirstOrDefaultAsync(s => s.EmployeeId == me.Id && s.End == null, ct)
                   ?? throw new BizException("not_in", "staff.Error.NotIn");
        open.Employee = me;
        var clock = await _scope.ClockAsync(ct);
        Close(open, clock, breakMinutes);
        await Db.SaveChangesAsync(ct);
        return ToDto(open, clock);
    }

    /// <summary>The pieces of working time of an employee from <paramref name="from"/> to <paramref name="to"/>: one's own, anybody's with <see cref="StaffModule.Read"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<WorkSessionDto>> SessionsAsync(Guid employeeId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var employee = await _scope.EmployeeAsync(employeeId, ct);
        _scope.DemandSee(employee);
        var clock = await _scope.ClockAsync(ct);
        var sessions = await Db.WorkSession.AsNoTracking()
            .Where(s => s.EmployeeId == employee.Id && s.WorkDate >= from && s.WorkDate <= to)
            .OrderBy(s => s.WorkDate).ThenBy(s => s.Start).ThenBy(s => s.Id)
            .ToListAsync(ct);
        foreach (var session in sessions)
        {
            session.Employee = employee;
        }

        return [.. sessions.Select(s => ToDto(s, clock))];
    }

    /// <summary>One piece of working time; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<WorkSessionDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return null;
        }

        var session = await Db.WorkSession.AsNoTracking().Include(s => s.Employee).FirstOrDefaultAsync(s => s.AppId == id, ct);
        if (session is null)
        {
            return null;
        }

        _scope.DemandSee(session.Employee);
        return ToDto(session, await _scope.ClockAsync(ct));
    }

    /// <summary>
    /// Enters a piece of working time afterwards: for oneself (<see cref="WorkSessionInput.EmployeeId"/> null or one's own) with
    /// <see cref="StaffModule.Self"/>, for anybody with <see cref="StaffModule.Manage"/>. The end lies after the start, nothing in the future.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>no_person</c>, <c>no_employee</c>, <c>not_found</c>, <c>end_before_start</c>, <c>in_future</c>,
    /// <c>out_of_range</c> (the break), <c>too_long</c> (the note).
    /// </exception>
    public async Task<WorkSessionDto> AddSessionAsync(WorkSessionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var employee = await _scope.EmployeeOrMeAsync(input.EmployeeId, ct);
        _scope.DemandChange(employee);
        var session = new WorkSession
        {
            AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            EmployeeId = employee.Id,
            Employee = employee,
        };
        await ApplyAsync(session, input, ct);
        Db.WorkSession.Add(session);
        await Db.SaveChangesAsync(ct);
        return ToDto(session, await _scope.ClockAsync(ct));
    }

    /// <summary>Corrects a piece of working time (one's own with <see cref="StaffModule.Self"/>, anybody's with <see cref="StaffModule.Manage"/>); an open one ends with it.</summary>
    /// <exception cref="BizException">as <see cref="AddSessionAsync"/>, and <c>conflict</c>.</exception>
    public async Task<WorkSessionDto> UpdateSessionAsync(Guid id, WorkSessionInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var session = await FindAsync(id, ct);
        _scope.DemandChange(session.Employee);
        Db.ExpectRevision(session, revision);
        await ApplyAsync(session, input, ct);
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw AlreadyIn();
        }

        return ToDto(session, await _scope.ClockAsync(ct));
    }

    /// <summary>Removes a piece of working time softly (one's own with <see cref="StaffModule.Self"/>, anybody's with <see cref="StaffModule.Manage"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task RemoveSessionAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        var session = await FindAsync(id, ct);
        _scope.DemandChange(session.Employee);
        Db.ExpectRevision(session, revision);
        Db.WorkSession.Remove(session);
        await Db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- the rules

    /// <summary>The employee of the account that acts, for clocking: a person (no key of a program), <see cref="StaffModule.Self"/>, an employee.</summary>
    private async Task<Employee> ClockerAsync(CancellationToken ct)
    {
        _scope.RequireCompany();
        if (_scope.Actor.PersonId is null)
        {
            throw new BizException("no_person", "staff.Error.NoPerson");
        }

        _scope.Actor.Demand(StaffModule.Self);
        return await _scope.MeAsync(ct) ?? throw new BizException("no_employee", "staff.Error.NoEmployee");
    }

    private async Task<WorkSession> FindAsync(Guid id, CancellationToken ct)
    {
        _scope.RequireCompany();
        return await Db.WorkSession.Include(s => s.Employee).FirstOrDefaultAsync(s => s.AppId == id, ct)
               ?? throw new BizException("not_found", "staff.Error.SessionNotFound");
    }

    private async Task ApplyAsync(WorkSession session, WorkSessionInput input, CancellationToken ct)
    {
        // times that stay as they are keep what clocking in and out knew about them: only then can the end lie before the start (02:50 to 02:10
        // in the night the clocks are put back)
        var (start, end) = (Minute(input.Start), Minute(input.End));
        var kept = session.WorkDate == input.WorkDate && session.Start == start && session.End == end;
        if (!kept && input.End <= input.Start)
        {
            throw new BizException("end_before_start", "staff.Error.EndBeforeStart") { Field = nameof(WorkSessionInput.End) };
        }

        var clock = await _scope.ClockAsync(ct);
        if (input.WorkDate > clock.Today || (input.WorkDate == clock.Today && input.End > clock.Minute))
        {
            throw new BizException("in_future", "staff.Error.InFuture") { Field = nameof(WorkSessionInput.WorkDate) };
        }

        var shift = kept ? session.ClockShiftMinutes : clock.ShiftBetween(input.WorkDate, start, end);
        var minutes = StaffRules.Minutes(start, end, shift);
        if (input.BreakMinutes is { } given && (given < 0 || given > minutes))
        {
            throw new BizException("out_of_range", "staff.Error.BreakTooLong") { Field = nameof(WorkSessionInput.BreakMinutes) };
        }

        var note = StaffScope.Text(input.Note, WorkSession.NoteLength, nameof(WorkSessionInput.Note));
        session.WorkDate = input.WorkDate;
        session.Start = start;
        session.End = end;
        session.ClockShiftMinutes = shift;
        session.BreakMinutes = input.BreakMinutes ?? SuggestedBreak(minutes);
        session.Note = note;
    }

    /// <summary>Ends <paramref name="session"/> now (one of an earlier day at 23:59) with the break given or the suggested one.</summary>
    private void Close(WorkSession session, StaffClock clock, int? breakMinutes)
    {
        var (end, shift) = EndOf(session, clock);
        var minutes = StaffRules.Minutes(session.Start, end, shift);
        (session.End, session.ClockShiftMinutes) = minutes > 0 ? (end, shift) : (session.Start, 0);
        session.BreakMinutes = Math.Clamp(breakMinutes ?? SuggestedBreak(minutes), 0, (int)minutes);
    }

    /// <summary>The break taken when none is given: the default break with <c>staff.autoBreak</c>, else none.</summary>
    private int SuggestedBreak(double minutes) =>
        _settings.GetBool(StaffModule.AutoBreak) ? StaffRules.DefaultBreak(minutes) : 0;

    private static (TimeOnly End, int ClockShiftMinutes) EndOf(WorkSession s, StaffClock clock) =>
        clock.EndOf(s.WorkDate, s.End, s.ClockShiftMinutes, s.CreateDate);

    private static TimeOnly Minute(TimeOnly time) => new(time.Hour, time.Minute);

    private static BizException AlreadyIn() => new("already_in", "staff.Error.AlreadyIn");

    private static WorkSessionDto ToDto(WorkSession s, StaffClock clock)
    {
        var (end, shift) = EndOf(s, clock);
        return new(s.AppId, s.Employee.AppId, s.WorkDate, s.Start, s.End, s.BreakMinutes, StaffRules.Hours(s.Start, end, s.BreakMinutes, shift), s.Note, s.Revision);
    }
}
