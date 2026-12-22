using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Lists;
using MatBiz.Staff.Data;
using MatBiz.Staff.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Staff.Business;

/// <summary>
/// Absences over whole days (E-13, port of generation 2's <c>RequestAbsenceAsync</c> and <c>DecideAsync</c>): a request needs at least one working
/// day (the person's pattern, without the company's holidays), overlaps no other absence that is not rejected or withdrawn, and as vacation fits
/// into what is free of the year. Sick leave is approved at once; vacation and other absences are decided by someone with
/// <see cref="StaffModule.Approve"/>, never by the person. An approved absence can be withdrawn until it begins, a request at any time.
/// <para>
/// Who sees what: one's own absences with <see cref="StaffModule.Self"/>; everybody's with <see cref="StaffModule.Read"/> or
/// <see cref="StaffModule.Approve"/>. The kind and the notes only reach the person and <see cref="StaffModule.Read"/> (an approver sees the kind of
/// an open request, which is never sick leave); the events carry neither.
/// </para>
/// </summary>
public sealed class AbsenceService
{
    /// <summary>The id of the list of absences (saved views are kept under it).</summary>
    public const string ListId = "staff.absences";

    /// <summary>The action that approves a request.</summary>
    public const string ApproveAction = "approve";

    /// <summary>The action that rejects a request.</summary>
    public const string RejectAction = "reject";

    /// <summary>The action that withdraws an absence.</summary>
    public const string WithdrawAction = "withdraw";

    private readonly StaffScope _scope;
    private readonly IPeopleReader _people;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal AbsenceService(StaffScope scope, IPeopleReader people)
    {
        _scope = scope;
        _people = people;
    }

    private StaffDbContext Db => _scope.Db;

    /// <summary>The list of absences (K-12): search in the name; filters status, kind (with <see cref="StaffModule.Read"/>) and employee.</summary>
    private static readonly ListSpec<Absence> AbsenceList = new()
    {
        Id = ListId,
        Title = "staff.List.Absences",
        Search = (absences, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return absences.Where(a => EF.Functions.ILike(a.Employee.FirstName, pattern, SqlLike.Escape) || EF.Functions.ILike(a.Employee.LastName, pattern, SqlLike.Escape));
        },
        Sorts =
        [
            SortSpec<Absence>.By("from", "staff.List.Sort.From", a => a.FromDate),
            SortSpec<Absence>.By("name", "staff.List.Sort.Name", a => a.Employee.LastName + " " + a.Employee.FirstName),
            SortSpec<Absence>.By("created", "staff.List.Sort.Created", a => a.CreateDate),
        ],
        DefaultSort = "from",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("employee", "staff.Column.Employee", Fixed: true),
            new ColumnSpec("kind", "staff.Column.Kind"),
            new ColumnSpec("from", "staff.Column.From"),
            new ColumnSpec("to", "staff.Column.To"),
            new ColumnSpec("days", "staff.Column.Days", Numeric: true),
            new ColumnSpec("status", "staff.Column.Status"),
        ],
    };

    private static readonly FilterSpec<Absence> StatusFilter = new(
        "status",
        "staff.List.Filter.Status",
        [.. Enum.GetValues<AbsenceStatus>().Select(s => new FilterOptionDto(s.ToString(), "staff.Status." + s))],
        (absences, value) => Enum.TryParse<AbsenceStatus>(value, out var status) ? absences.Where(a => a.Status == status) : absences);

    private static readonly FilterSpec<Absence> KindFilter = new(
        "kind",
        "staff.List.Filter.Kind",
        [.. Enum.GetValues<AbsenceKind>().Select(k => new FilterOptionDto(k.ToString(), "staff.Kind." + k))],
        (absences, value) => Enum.TryParse<AbsenceKind>(value, out var kind) ? absences.Where(a => a.Kind == kind) : absences);

    /// <summary>What the list of absences offers to the one who acts: the kind only as a filter with <see cref="StaffModule.Read"/>.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) => (await SpecAsync(ct)).Describe(_scope.Actor.Language);

    /// <summary>One page of the absences the one who acts may see (search, filters, sort, page of <paramref name="request"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c> without any right of the module.</exception>
    public async Task<PageResult<AbsenceDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var visible = await VisibleAsync(ct);
        if (visible is null)
        {
            return new PageResult<AbsenceDto>([], 0, 0, 1, AbsenceList.PageSize);
        }

        var page = await ListRunner.RunAsync(visible, request, await SpecAsync(ct), Projection, ct);
        return page with { Items = await ShapeAsync(page.Items, ct) };
    }

    /// <summary>The absences of <paramref name="query"/> the one who acts may see, newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c> (somebody else's without the right), <c>not_found</c> (an unknown employee).</exception>
    public async Task<IReadOnlyList<AbsenceDto>> ListAsync(AbsenceQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var visible = await VisibleAsync(ct);
        if (visible is null)
        {
            return [];
        }

        if (query.EmployeeId is { } id)
        {
            var employee = await _scope.EmployeeAsync(id, ct);
            if (!_scope.MaySee(employee) && !_scope.Actor.Has(StaffModule.Approve))
            {
                throw StaffScope.Forbidden();
            }

            visible = visible.Where(a => a.EmployeeId == employee.Id);
        }

        if (query.Status is { } status)
        {
            visible = visible.Where(a => a.Status == status);
        }

        if (query.Year is { } year)
        {
            var first = new DateOnly(year, 1, 1);
            var last = new DateOnly(year, 12, 31);
            visible = visible.Where(a => a.FromDate <= last && a.ToDate >= first);
        }

        if (query.From is { } from)
        {
            visible = visible.Where(a => a.ToDate >= from);
        }

        if (query.To is { } to)
        {
            visible = visible.Where(a => a.FromDate <= to);
        }

        var rows = await visible.OrderByDescending(a => a.FromDate).ThenByDescending(a => a.Id).Take(500).Select(Projection).ToListAsync(ct);
        return await ShapeAsync(rows, ct);
    }

    /// <summary>One absence; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: somebody else's without <see cref="StaffModule.Read"/> or <see cref="StaffModule.Approve"/>.</exception>
    public async Task<AbsenceDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return null;
        }

        var absence = await Db.Absence.AsNoTracking().Include(a => a.Employee).FirstOrDefaultAsync(a => a.AppId == id, ct);
        if (absence is null)
        {
            return null;
        }

        DemandSee(absence);
        return (await ShapeAsync([Project(absence)], ct))[0];
    }

    /// <summary>
    /// Asks for an absence (sick leave: reports it, approved at once) for <paramref name="employeeId"/> (null: the account that acts): one's own with
    /// <see cref="StaffModule.Self"/>, anybody's with <see cref="StaffModule.Manage"/>. Publishes <see cref="StaffModule.AbsenceRequestedEvent"/>
    /// (sick leave: <see cref="StaffModule.AbsenceDecidedEvent"/>).
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>no_person</c>, <c>no_employee</c>, <c>not_found</c>, <c>end_before_start</c>, <c>span_too_long</c>,
    /// <c>no_working_day</c>, <c>overlap</c>, <c>not_enough_vacation</c>, <c>too_long</c>.
    /// </exception>
    public async Task<AbsenceDto> RequestAsync(Guid? employeeId, AbsenceInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var employee = await _scope.EmployeeOrMeAsync(employeeId ?? input.EmployeeId, ct);
        _scope.DemandChange(employee);
        if (!Enum.IsDefined(input.Kind))
        {
            throw new BizException("invalid", "staff.Error.Kind") { Field = nameof(AbsenceInput.Kind) };
        }

        if (input.ToDate < input.FromDate)
        {
            throw new BizException("end_before_start", "staff.Error.ToBeforeFrom") { Field = nameof(AbsenceInput.ToDate) };
        }

        // a mistyped year would block every later request of the person
        var longest = input.Kind == AbsenceKind.Sick ? StaffRules.MaxSickDays : StaffRules.MaxAbsenceDays;
        if (input.ToDate.DayNumber - input.FromDate.DayNumber >= longest)
        {
            throw new BizException("span_too_long", "staff.Error.SpanTooLong", longest) { Field = nameof(AbsenceInput.ToDate) };
        }

        var note = StaffScope.Text(input.Note, Absence.NoteLength, nameof(AbsenceInput.Note));

        // one request per person at a time: a second one waits here and then finds the first
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        await _scope.LockAsync(employee, ct);
        var workdays = StaffScope.Workdays(employee);
        var holidays = await _scope.HolidaysAsync(new DateOnly(input.FromDate.Year, 1, 1), new DateOnly(input.ToDate.Year, 12, 31), ct);
        var days = StaffRules.WorkingDays(input.FromDate, input.ToDate, workdays, holidays);
        if (days == 0)
        {
            throw new BizException("no_working_day", "staff.Error.NoWorkingDay") { Field = nameof(AbsenceInput.FromDate) };
        }

        if (await Db.Absence.AnyAsync(
                a => a.EmployeeId == employee.Id && a.Status != AbsenceStatus.Rejected && a.Status != AbsenceStatus.Withdrawn
                     && a.FromDate <= input.ToDate && a.ToDate >= input.FromDate,
                ct))
        {
            throw new BizException("overlap", "staff.Error.Overlap") { Field = nameof(AbsenceInput.FromDate) };
        }

        if (input.Kind == AbsenceKind.Vacation)
        {
            await CheckVacationAsync(employee, input.FromDate, input.ToDate, days, workdays, holidays, null, ct);
        }

        var sick = input.Kind == AbsenceKind.Sick;
        var absence = new Absence
        {
            AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            EmployeeId = employee.Id,
            Employee = employee,
            Kind = input.Kind,
            FromDate = input.FromDate,
            ToDate = input.ToDate,
            Days = days,
            Note = note,
            Status = sick ? AbsenceStatus.Approved : AbsenceStatus.Requested,
            DecidedDate = sick ? _scope.Host.Clock.GetUtcNow().UtcDateTime : null,
        };
        Db.Absence.Add(absence);
        Db.Publish(sick ? StaffModule.AbsenceDecidedEvent : StaffModule.AbsenceRequestedEvent, 1, Payload(absence));
        await Db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ShapeAsync([Project(absence)], ct))[0];
    }

    /// <summary>
    /// Approves or rejects a request (<see cref="StaffModule.Approve"/>; never one's own, an administrator's neither) and publishes
    /// <see cref="StaffModule.AbsenceDecidedEvent"/>. An approved vacation is checked against what is free once more (the entitlement may be lower
    /// than when it was asked for); rejecting is always possible.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>own_request</c>, <c>already_decided</c>, <c>not_enough_vacation</c>, <c>too_long</c>.
    /// </exception>
    public async Task<AbsenceDto> DecideAsync(Guid id, bool approve, string? note = null, CancellationToken ct = default)
    {
        _scope.RequireCompany();
        _scope.Actor.Demand(StaffModule.Approve);
        var absence = await FindAsync(id, ct);
        if (absence.Employee.PersonId is { } person && person == _scope.Actor.PersonId)
        {
            throw new BizException("own_request", "staff.Error.OwnRequest");
        }

        var word = StaffScope.Text(note, Absence.NoteLength, "note");
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        await _scope.LockAsync(absence.Employee, ct);
        await Db.Entry(absence).ReloadAsync(ct);
        if (absence.Status != AbsenceStatus.Requested)
        {
            throw new BizException("already_decided", "staff.Error.AlreadyDecided");
        }

        if (approve && absence.Kind == AbsenceKind.Vacation)
        {
            var holidays = await _scope.HolidaysAsync(new DateOnly(absence.FromDate.Year, 1, 1), new DateOnly(absence.ToDate.Year, 12, 31), ct);
            await CheckVacationAsync(absence.Employee, absence.FromDate, absence.ToDate, absence.Days, StaffScope.Workdays(absence.Employee), holidays, absence, ct);
        }

        absence.Status = approve ? AbsenceStatus.Approved : AbsenceStatus.Rejected;
        absence.DecidedById = _scope.Actor.PersonId;
        absence.DecidedDate = _scope.Host.Clock.GetUtcNow().UtcDateTime;
        absence.DecisionNote = word;
        Db.Publish(StaffModule.AbsenceDecidedEvent, 1, Payload(absence));
        await Db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ShapeAsync([Project(absence)], ct))[0];
    }

    /// <summary>
    /// Withdraws an absence: one's own with <see cref="StaffModule.Self"/>, anybody's with <see cref="StaffModule.Manage"/>; a request at any time, an
    /// approved absence until its first day, with <see cref="StaffModule.Manage"/> also after it (a sick leave reported by mistake). Publishes
    /// <see cref="StaffModule.AbsenceDecidedEvent"/> with the status <c>Withdrawn</c>.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>already_begun</c>, <c>not_withdrawable</c>.</exception>
    public async Task<AbsenceDto> WithdrawAsync(Guid id, CancellationToken ct = default)
    {
        _scope.RequireCompany();
        var absence = await FindAsync(id, ct);
        _scope.DemandChange(absence.Employee);
        var today = await _scope.TodayAsync(ct);
        switch (absence.Status)
        {
            case AbsenceStatus.Requested:
                break;
            case AbsenceStatus.Approved when absence.FromDate > today || _scope.Actor.Has(StaffModule.Manage):
                break;
            case AbsenceStatus.Approved:
                throw new BizException("already_begun", "staff.Error.AlreadyBegun");
            default:
                throw new BizException("not_withdrawable", "staff.Error.NotWithdrawable");
        }

        absence.Status = AbsenceStatus.Withdrawn;
        Db.Publish(StaffModule.AbsenceDecidedEvent, 1, Payload(absence));
        await Db.SaveChangesAsync(ct);
        return (await ShapeAsync([Project(absence)], ct))[0];
    }

    /// <summary>
    /// The absences of a month as a table: every employee who works in it, the working days they are absent (requested and approved), the
    /// holidays. Needs <see cref="StaffModule.Read"/>.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>invalid</c> (a month outside 1 to 12 or a year outside 2000 to 2100).</exception>
    public async Task<AbsenceCalendarDto> CalendarAsync(int year, int month, CancellationToken ct = default)
    {
        if (year is < 2000 or > 2100 || month is < 1 or > 12)
        {
            throw new BizException("invalid", "staff.Error.Month") { Field = "month" };
        }

        _scope.Actor.Demand(StaffModule.Read);
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var days = Enumerable.Range(0, last.Day).Select(first.AddDays).ToList();
        if (_scope.Actor.CompanyId is null)
        {
            return new AbsenceCalendarDto(year, month, days, [], []);
        }

        var holidays = await Db.Holiday.AsNoTracking().Where(h => h.Date >= first && h.Date <= last).OrderBy(h => h.Date)
            .Select(h => new HolidayDto(h.AppId, h.Date, h.Name, h.Revision)).ToListAsync(ct);
        var holidayDates = holidays.Select(h => h.Date).ToHashSet();
        var employees = await Db.Employee.AsNoTracking()
            .Where(e => (e.EntryDate == null || e.EntryDate <= last) && (e.ExitDate == null || e.ExitDate >= first))
            .OrderBy(e => e.LastName).ThenBy(e => e.FirstName).ThenBy(e => e.Id)
            .ToListAsync(ct);
        var ids = employees.Select(e => e.Id).ToList();
        var absences = await Db.Absence.AsNoTracking()
            .Where(a => ids.Contains(a.EmployeeId) && (a.Status == AbsenceStatus.Requested || a.Status == AbsenceStatus.Approved) && a.FromDate <= last && a.ToDate >= first)
            .ToListAsync(ct);
        var rows = employees.Select(e =>
        {
            var pattern = StaffScope.Workdays(e);
            var cells = absences.Where(a => a.EmployeeId == e.Id)
                .SelectMany(a => days.Where(d => d >= a.FromDate && d <= a.ToDate && pattern.Contains(d.DayOfWeek) && !holidayDates.Contains(d))
                    .Select(d => new AbsenceCalendarCellDto(d, a.Kind, a.Status, a.AppId)))
                .OrderBy(c => c.Date)
                .ToList();
            return new AbsenceCalendarRowDto(e.AppId, e.FullName, cells);
        }).ToList();
        return new AbsenceCalendarDto(year, month, days, holidays, rows);
    }

    /// <summary>How many requests wait for a decision (the menu's badge, the tile).</summary>
    public async Task<int> OpenCountAsync(CancellationToken ct = default) =>
        _scope.Actor.CompanyId is null || !_scope.Actor.Has(StaffModule.Approve) ? 0 : await Db.Absence.OfCurrentEmployees().CountAsync(a => a.Status == AbsenceStatus.Requested, ct);

    /// <summary>What became of an absence (for the module's handler, as the system); null when it or its employee is gone.</summary>
    internal async Task<AbsenceStatus?> StatusOfAsync(Guid id, CancellationToken ct) =>
        await Db.Absence.AsNoTracking().OfCurrentEmployees().Where(a => a.AppId == id).Select(a => (AbsenceStatus?)a.Status).FirstOrDefaultAsync(ct);

    /// <summary>Who decided an absence (for the module's handler, as the system): the person; null for nobody, the system or sick leave.</summary>
    internal async Task<long?> DecidedByAsync(Guid id, CancellationToken ct) =>
        await Db.Absence.AsNoTracking().Where(a => a.AppId == id).Select(a => a.DecidedById).FirstOrDefaultAsync(ct);

    /// <summary>The payload of the events of an absence: who, when, days, status – never the kind or a note.</summary>
    internal static AbsenceEvent Payload(Absence a) =>
        new(a.AppId, a.Employee.AppId, a.Employee.FullName, a.Employee.PersonId, a.FromDate, a.ToDate, a.Days, a.Status);

    // ------------------------------------------------------------------------------------------------------------- the rules

    /// <summary>
    /// Vacation fits into what is free in each year it touches: the entitlement of the year minus what is approved and requested there, without
    /// <paramref name="decided"/>, the request that is decided now (null for a new one).
    /// </summary>
    private async Task CheckVacationAsync(
        Employee employee, DateOnly from, DateOnly to, decimal days, IReadOnlyList<DayOfWeek> workdays, HashSet<DateOnly> holidays, Absence? decided, CancellationToken ct)
    {
        var except = decided?.Id ?? 0;
        for (var year = from.Year; year <= to.Year; year++)
        {
            var first = new DateOnly(year, 1, 1);
            var last = new DateOnly(year, 12, 31);
            var spans = await Db.Absence.AsNoTracking()
                .Where(a => a.EmployeeId == employee.Id && a.Id != except && a.Kind == AbsenceKind.Vacation && (a.Status == AbsenceStatus.Approved || a.Status == AbsenceStatus.Requested)
                            && a.FromDate <= last && a.ToDate >= first)
                .Select(a => new AbsenceSpan(a.Kind, a.Status, a.FromDate, a.ToDate, a.Days))
                .ToListAsync(ct);
            var used = spans.Sum(s => StaffRules.DaysWithin(s, first, last, workdays, holidays));
            var free = employee.VacationDays - used;
            var wanted = from.Year == to.Year ? days : StaffRules.DaysWithin(new AbsenceSpan(AbsenceKind.Vacation, AbsenceStatus.Requested, from, to, days), first, last, workdays, holidays);
            if (wanted > free)
            {
                throw new BizException("not_enough_vacation", "staff.Error.NotEnoughVacation", Math.Max(0, free), year) { Field = decided is null ? nameof(AbsenceInput.ToDate) : null };
            }
        }
    }

    /// <summary>The absences the one who acts may see; null without a company. Everybody's with read or approve, else one's own.</summary>
    private async Task<IQueryable<Absence>?> VisibleAsync(CancellationToken ct)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return null;
        }

        var absences = Db.Absence.AsNoTracking().OfCurrentEmployees();
        if (_scope.Actor.Has(StaffModule.Read) || _scope.Actor.Has(StaffModule.Approve))
        {
            return absences;
        }

        if (!_scope.Actor.Has(StaffModule.Self))
        {
            throw StaffScope.Forbidden();
        }

        var me = await _scope.MeAsync(ct);
        var mine = me?.Id ?? -1;
        return absences.Where(a => a.EmployeeId == mine);
    }

    private void DemandSee(Absence absence)
    {
        if (!_scope.MaySee(absence.Employee) && !_scope.Actor.Has(StaffModule.Approve))
        {
            throw StaffScope.Forbidden();
        }
    }

    private async Task<Absence> FindAsync(Guid id, CancellationToken ct)
    {
        _scope.RequireCompany();
        return await Db.Absence.Include(a => a.Employee).FirstOrDefaultAsync(a => a.AppId == id, ct)
               ?? throw new BizException("not_found", "staff.Error.AbsenceNotFound");
    }

    private async Task<ListSpec<Absence>> SpecAsync(CancellationToken ct)
    {
        var filters = new List<FilterSpec<Absence>> { StatusFilter };
        if (_scope.Actor.Has(StaffModule.Read))
        {
            filters.Add(KindFilter);
        }

        if (_scope.Actor.CompanyId is not null && (_scope.Actor.Has(StaffModule.Read) || _scope.Actor.Has(StaffModule.Approve)))
        {
            var employees = await Db.Employee.AsNoTracking().OrderBy(e => e.LastName).ThenBy(e => e.FirstName).Take(500)
                .Select(e => new { e.AppId, e.FirstName, e.LastName }).ToListAsync(ct);
            filters.Add(new FilterSpec<Absence>(
                "employee",
                Kernel.Texts.Text.In(_scope.Actor.Language, "staff.List.Filter.Employee"),
                [.. employees.Select(e => new FilterOptionDto(e.AppId.ToString("D"), (e.FirstName + " " + e.LastName).Trim()))],
                (absences, value) => Guid.TryParse(value, out var id) ? absences.Where(a => a.Employee.AppId == id) : absences) { Literal = true });
        }

        return AbsenceList with { Filters = filters };
    }

    private static readonly System.Linq.Expressions.Expression<Func<Absence, AbsenceDto>> Projection = a =>
        new AbsenceDto(a.AppId, a.Employee.AppId, (a.Employee.FirstName + " " + a.Employee.LastName).Trim(), a.Kind, a.FromDate, a.ToDate, a.Days, a.Status, a.Note, a.Revision)
        {
            DecidedBy = a.DecidedById == null ? null : a.DecidedById.ToString(),
            DecidedDate = a.DecidedDate,
            DecisionNote = a.DecisionNote,
            Created = a.CreateDate,
        };

    private static AbsenceDto Project(Absence a) =>
        new(a.AppId, a.Employee.AppId, a.Employee.FullName, a.Kind, a.FromDate, a.ToDate, a.Days, a.Status, a.Note, a.Revision)
        {
            DecidedBy = a.DecidedById?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            DecidedDate = a.DecidedDate,
            DecisionNote = a.DecisionNote,
            Created = a.CreateDate,
        };

    /// <summary>
    /// What the one who acts may know of <paramref name="rows"/>: the kind and the notes for the person and <see cref="StaffModule.Read"/> (an
    /// approver the kind of an open request); the name of the one who decided and when, and the revision, for the same (sick leave is the one kind
    /// nobody decides, so it alone is approved in its first revision); the actions allowed now.
    /// </summary>
    private async Task<IReadOnlyList<AbsenceDto>> ShapeAsync(IReadOnlyList<AbsenceDto> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return rows;
        }

        var actor = _scope.Actor;
        var me = await _scope.MeAsync(ct);
        var own = me is not null && _scope.IsOwn(me.PersonId) ? me.AppId : (Guid?)null;
        var today = await _scope.TodayAsync(ct);
        var deciders = rows.Select(r => long.TryParse(r.DecidedBy, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : (long?)null).OfType<long>().Distinct().ToList();
        var names = deciders.Count == 0 ? [] : (await _people.FindAsync(deciders, ct)).ToDictionary(p => p.PersonId.ToString(System.Globalization.CultureInfo.InvariantCulture), p => p.Name);
        var result = new List<AbsenceDto>(rows.Count);
        foreach (var row in rows)
        {
            var isOwn = own == row.EmployeeId;
            var details = actor.Has(StaffModule.Read) || isOwn;
            var kindVisible = details || (actor.Has(StaffModule.Approve) && row.Status == AbsenceStatus.Requested);
            var actions = new List<string>();
            if (row.Status == AbsenceStatus.Requested && actor.Has(StaffModule.Approve) && !isOwn && !IsOwnPerson(row, me))
            {
                actions.Add(ApproveAction);
                actions.Add(RejectAction);
            }

            if (actor.Has(StaffModule.Manage)
                    ? row.Status is AbsenceStatus.Requested or AbsenceStatus.Approved
                    : isOwn && (row.Status == AbsenceStatus.Requested || (row.Status == AbsenceStatus.Approved && row.FromDate > today)))
            {
                actions.Add(WithdrawAction);
            }

            result.Add(row with
            {
                Kind = kindVisible ? row.Kind : null,
                Revision = kindVisible ? row.Revision : 0,
                Note = details ? row.Note : null,
                DecisionNote = details ? row.DecisionNote : null,
                DecidedBy = details && row.DecidedBy is { } by ? names.GetValueOrDefault(by) : null,
                DecidedDate = details ? row.DecidedDate : null,
                Actions = actions,
            });
        }

        return result;
    }

    // an administrator without Self is the person of its own employee too: it never decides its own request
    private bool IsOwnPerson(AbsenceDto row, Employee? me) => me is not null && me.AppId == row.EmployeeId && me.PersonId == _scope.Actor.PersonId;
}
