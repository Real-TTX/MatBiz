using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using MatBiz.Staff.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Staff.Business;

/// <summary>
/// The employees of the company (E-13, port of generation 2's <c>HrService.SaveAsync</c>, on DTOs) for pages and API alike: the list, one
/// employee, the one of the account that acts, create, change, delete, and the figures of a year. Reading everybody needs
/// <see cref="StaffModule.Read"/>, one's own <see cref="StaffModule.Self"/>; writing <see cref="StaffModule.Manage"/>. The personnel number comes
/// from the range <c>staff.employee</c> (K-08); an account belongs to at most one employee and must be a member of the company.
/// </summary>
public sealed class EmployeeService
{
    /// <summary>The id of the list of employees (saved views are kept under it).</summary>
    public const string ListId = "staff.employees";

    private readonly StaffScope _scope;
    private readonly INumbers _numbers;
    private readonly ICustomFields _fields;
    private readonly IPeopleReader _people;
    private readonly ISettingValues _settings;

    // the scope is internal, so the constructor is too: the module registers a factory (StaffModule.ConfigureServices)
    internal EmployeeService(StaffScope scope, INumbers numbers, ICustomFields fields, IPeopleReader people, ISettingValues settings)
    {
        _scope = scope;
        _numbers = numbers;
        _fields = fields;
        _people = people;
        _settings = settings;
    }

    /// <summary>The list of employees (K-12): search in name, number, position and department; filters state and department; three sorts.</summary>
    private static readonly ListSpec<Employee> EmployeeList = new()
    {
        Id = ListId,
        Title = "staff.List.Employees",
        Search = (employees, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return employees.Where(e =>
                EF.Functions.ILike(e.FirstName, pattern, SqlLike.Escape)
                || EF.Functions.ILike(e.LastName, pattern, SqlLike.Escape)
                || EF.Functions.ILike(e.PersonnelNumber, pattern, SqlLike.Escape)
                || (e.Position != null && EF.Functions.ILike(e.Position, pattern, SqlLike.Escape))
                || (e.Department != null && EF.Functions.ILike(e.Department, pattern, SqlLike.Escape)));
        },
        Sorts =
        [
            SortSpec<Employee>.By("name", "staff.List.Sort.Name", e => e.LastName + " " + e.FirstName),
            SortSpec<Employee>.By("number", "staff.List.Sort.Number", e => e.PersonnelNumber),
            SortSpec<Employee>.By("entry", "staff.List.Sort.Entry", e => e.EntryDate),
        ],
        DefaultSort = "name",
        Columns =
        [
            new ColumnSpec("name", "staff.Column.Name", Fixed: true),
            new ColumnSpec("number", "staff.Column.Number"),
            new ColumnSpec("position", "staff.Column.Position"),
            new ColumnSpec("department", "staff.Column.Department"),
            new ColumnSpec("hours", "staff.Column.WeeklyHours", Numeric: true),
            new ColumnSpec("vacation", "staff.Column.VacationDays", Numeric: true),
            new ColumnSpec("entry", "staff.Column.Entry"),
            new ColumnSpec("exit", "staff.Column.Exit", Visible: false),
        ],
    };

    /// <summary>What the list of employees offers, in the language of the one who acts (the departments of the company as a filter).</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) => (await SpecAsync(ct)).Describe(_scope.Actor.Language);

    /// <summary>One page of the employees (search, filters, sort, page of <paramref name="request"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c> without <see cref="StaffModule.Read"/>.</exception>
    public async Task<PageResult<EmployeeDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Actor.Demand(StaffModule.Read);
        if (_scope.Actor.CompanyId is null)
        {
            return new PageResult<EmployeeDto>([], 0, 0, 1, EmployeeList.PageSize);
        }

        var today = await _scope.TodayAsync(ct);
        var page = await ListRunner.RunAsync(_scope.Db.Employee.AsNoTracking(), request, await SpecAsync(ct), Projection(today), ct);
        return page with { Items = await WithPersonsAsync(page.Items, ct) };
    }

    /// <summary>The employees of <paramref name="query"/>, by name.</summary>
    /// <exception cref="BizException"><c>forbidden</c> without <see cref="StaffModule.Read"/>.</exception>
    public async Task<IReadOnlyList<EmployeeDto>> ListAsync(EmployeeQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _scope.Actor.Demand(StaffModule.Read);
        if (_scope.Actor.CompanyId is null)
        {
            return [];
        }

        var today = await _scope.TodayAsync(ct);
        var employees = _scope.Db.Employee.AsNoTracking();
        if (StaffScope.Clean(query.Search) is { } text)
        {
            employees = EmployeeList.Search!(employees, text);
        }

        if (query.ActiveOnly)
        {
            employees = employees.Where(e => e.ExitDate == null || e.ExitDate >= today);
        }

        var rows = await employees.OrderBy(e => e.LastName).ThenBy(e => e.FirstName).ThenBy(e => e.Id).Select(Projection(today)).ToListAsync(ct);
        return await WithPersonsAsync(rows, ct);
    }

    /// <summary>One employee; null when there is none. Somebody else's needs <see cref="StaffModule.Read"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<EmployeeDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return null;
        }

        var employee = await _scope.Db.Employee.AsNoTracking().FirstOrDefaultAsync(e => e.AppId == id, ct);
        if (employee is null)
        {
            return null;
        }

        _scope.DemandSee(employee);
        return await ToDtoAsync(employee, ct);
    }

    /// <summary>The employee of the account that acts; null without one (or without <see cref="StaffModule.Self"/> and <see cref="StaffModule.Read"/>).</summary>
    public async Task<EmployeeDto?> MeAsync(CancellationToken ct = default)
    {
        if (await _scope.MeAsync(ct) is not { } me || !_scope.MaySee(me))
        {
            return null;
        }

        return await ToDtoAsync(me, ct);
    }

    /// <summary>
    /// Creates an employee with the next personnel number (<see cref="EmployeeInput.Id"/> is the id a client chose, or null) and publishes
    /// <see cref="StaffModule.EmployeeCreatedEvent"/>.
    /// </summary>
    /// <param name="input">What makes the employee.</param>
    /// <param name="custom">The custom fields of a form (key to texts); null takes <see cref="EmployeeInput.CustomFields"/>.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>too_long</c>, <c>out_of_range</c>, <c>invalid</c>, <c>exit_before_entry</c>,
    /// <c>not_member</c>, <c>person_taken</c>; custom fields: <see cref="EmployeeFieldsException"/>.
    /// </exception>
    public async Task<EmployeeDto> CreateAsync(EmployeeInput input, IReadOnlyDictionary<string, string[]>? custom = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.RequireCompany();
        _scope.Actor.Demand(StaffModule.Manage);
        var employee = new Employee
        {
            AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            WeeklyHours = _settings.GetDecimal(StaffModule.DefaultWeeklyHours, 40m),
            VacationDays = _settings.GetInt(StaffModule.DefaultVacationDays, 30),
        };
        await ApplyAsync(employee, input, custom, ct);

        var today = await _scope.TodayAsync(ct);
        _scope.Db.Employee.Add(employee);
        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            employee.PersonnelNumber = await _numbers.NextAsync(_scope.Db, StaffModule.EmployeeRange, today, ct);
            _scope.Db.Publish(StaffModule.EmployeeCreatedEvent, 1, Payload(employee));
            if (employee.ExitDate is not null)
            {
                _scope.Db.Publish(StaffModule.EmployeeLeftEvent, 1, Payload(employee));
            }

            await SaveAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await ToDtoAsync(employee, ct);
    }

    /// <summary>Changes an employee; a new exit date publishes <see cref="StaffModule.EmployeeLeftEvent"/>.</summary>
    /// <param name="id">The employee.</param>
    /// <param name="input">What makes it now.</param>
    /// <param name="revision">The revision the caller saw; null checks nothing.</param>
    /// <param name="custom">The custom fields of a form; null takes <see cref="EmployeeInput.CustomFields"/>.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">as <see cref="CreateAsync"/>, and <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task<EmployeeDto> SaveAsync(Guid id, EmployeeInput input, long? revision, IReadOnlyDictionary<string, string[]>? custom = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.RequireCompany();
        _scope.Actor.Demand(StaffModule.Manage);
        var employee = await _scope.EmployeeAsync(id, ct);
        _scope.Db.ExpectRevision(employee, revision);
        var exitBefore = employee.ExitDate;
        await ApplyAsync(employee, input, custom, ct);
        if (employee.ExitDate is not null && employee.ExitDate != exitBefore)
        {
            _scope.Db.Publish(StaffModule.EmployeeLeftEvent, 1, Payload(employee));
        }

        await SaveAsync(ct);
        return await ToDtoAsync(employee, ct);
    }

    /// <summary>
    /// Deletes an employee softly: the row, its times and absences stay (the account is free for another employee). Requests that still wait are
    /// withdrawn (<see cref="StaffModule.AbsenceDecidedEvent"/>): nobody could decide them any more.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.RequireCompany();
        _scope.Actor.Demand(StaffModule.Manage);
        var employee = await _scope.EmployeeAsync(id, ct);
        await using var transaction = await _scope.Db.Database.BeginTransactionAsync(ct);
        await _scope.LockAsync(employee, ct);
        _scope.Db.ExpectRevision(employee, revision);
        foreach (var request in await _scope.Db.Absence.Where(a => a.EmployeeId == employee.Id && a.Status == AbsenceStatus.Requested).ToListAsync(ct))
        {
            request.Status = AbsenceStatus.Withdrawn;
            _scope.Db.Publish(StaffModule.AbsenceDecidedEvent, 1, AbsenceService.Payload(request));
        }

        // the state itself, not Remove: EF would cut the requests off from an employee it takes for gone
        employee.UpdateState = UpdateState.Deleted;
        await _scope.Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>The figures of an employee in <paramref name="year"/>: one's own, or anybody's with <see cref="StaffModule.Read"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>invalid</c> (a year before 2000 or after 2100).</exception>
    public async Task<YearSummaryDto> YearAsync(Guid id, int year, CancellationToken ct = default)
    {
        CheckYear(year);
        var employee = await _scope.EmployeeAsync(id, ct);
        _scope.DemandSee(employee);
        return (await YearsOfAsync([employee], year, ct))[0];
    }

    /// <summary>The figures of every employee who works in <paramref name="year"/>, by name.</summary>
    /// <exception cref="BizException"><c>forbidden</c> without <see cref="StaffModule.Read"/>, <c>invalid</c>.</exception>
    public async Task<IReadOnlyList<YearSummaryDto>> YearsAsync(int year, CancellationToken ct = default)
    {
        CheckYear(year);
        _scope.Actor.Demand(StaffModule.Read);
        if (_scope.Actor.CompanyId is null)
        {
            return [];
        }

        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        var employees = await _scope.Db.Employee.AsNoTracking()
            .Where(e => (e.EntryDate == null || e.EntryDate <= last) && (e.ExitDate == null || e.ExitDate >= first))
            .OrderBy(e => e.LastName).ThenBy(e => e.FirstName).ThenBy(e => e.Id)
            .ToListAsync(ct);
        return await YearsOfAsync(employees, year, ct);
    }

    /// <summary>The figures of <paramref name="employees"/> in <paramref name="year"/> with three queries (absences, times, holidays).</summary>
    internal async Task<IReadOnlyList<YearSummaryDto>> YearsOfAsync(IReadOnlyList<Employee> employees, int year, CancellationToken ct)
    {
        if (employees.Count == 0)
        {
            return [];
        }

        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        var ids = employees.Select(e => e.Id).ToList();
        var clock = await _scope.ClockAsync(ct);
        var today = clock.Today;
        var absences = await _scope.Db.Absence.AsNoTracking()
            .Where(a => ids.Contains(a.EmployeeId) && a.FromDate <= last && a.ToDate >= first)
            .Select(a => new { a.EmployeeId, Span = new AbsenceSpan(a.Kind, a.Status, a.FromDate, a.ToDate, a.Days) })
            .ToListAsync(ct);
        var sessions = await _scope.Db.WorkSession.AsNoTracking()
            .Where(s => ids.Contains(s.EmployeeId) && s.WorkDate >= first && s.WorkDate <= last && s.WorkDate <= today)
            .Select(s => new { s.EmployeeId, s.WorkDate, s.Start, s.End, s.BreakMinutes, s.ClockShiftMinutes, s.CreateDate })
            .ToListAsync(ct);

        // a span across the turn of the year needs the holidays of the next or the last year too
        var holidays = await _scope.HolidaysAsync(first.AddYears(-1), last.AddYears(1), ct);
        var result = new List<YearSummaryDto>(employees.Count);
        foreach (var employee in employees)
        {
            var worked = sessions.Where(s => s.EmployeeId == employee.Id)
                .Sum(s =>
                {
                    var (end, shift) = clock.EndOf(s.WorkDate, s.End, s.ClockShiftMinutes, s.CreateDate);
                    return StaffRules.Hours(s.Start, end, s.BreakMinutes, shift);
                });
            var figures = StaffRules.YearSummary(
                year,
                today,
                employee.VacationDays,
                employee.WeeklyHours,
                StaffScope.Workdays(employee),
                employee.EntryDate,
                employee.ExitDate,
                holidays,
                absences.Where(a => a.EmployeeId == employee.Id).Select(a => a.Span),
                worked);
            result.Add(new YearSummaryDto(
                employee.AppId,
                employee.FullName,
                year,
                figures.Entitlement,
                figures.VacationTaken,
                figures.VacationRequested,
                figures.VacationLeft,
                figures.SickDays,
                figures.WorkedHours,
                figures.TargetHours,
                figures.Balance));
        }

        return result;
    }

    /// <summary>The members of the company an employee can be linked to: those of no other employee (and the one of <paramref name="employee"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c> without <see cref="StaffModule.Manage"/>.</exception>
    public async Task<IReadOnlyList<PersonRefDto>> FreePersonsAsync(Guid? employee = null, CancellationToken ct = default)
    {
        _scope.Actor.Demand(StaffModule.Manage);
        if (_scope.Actor.CompanyId is null)
        {
            return [];
        }

        var taken = (await _scope.Db.Employee.AsNoTracking().Where(e => e.PersonId != null && e.AppId != employee).Select(e => e.PersonId!.Value).ToListAsync(ct)).ToHashSet();
        return [.. (await _people.MembersAsync(ct)).Where(p => !taken.Contains(p.PersonId))];
    }

    /// <summary>The departments in use, sorted (suggestions of a form, the filter).</summary>
    public async Task<IReadOnlyList<string>> DepartmentsAsync(CancellationToken ct = default)
    {
        if (_scope.Actor.CompanyId is null || !_scope.Actor.Has(StaffModule.Read))
        {
            return [];
        }

        return await _scope.Db.Employee.AsNoTracking().Where(e => e.Department != null).Select(e => e.Department!).Distinct().OrderBy(d => d).Take(200).ToListAsync(ct);
    }

    /// <summary>Today in the company's time zone (the host's clock): the default of a year or a span on the pages and in the API.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct = default) => _scope.TodayAsync(ct);

    /// <summary>The payload of the events of an employee.</summary>
    internal static EmployeeEvent Payload(Employee e) => new(e.AppId, e.PersonnelNumber, e.FullName, e.EntryDate, e.ExitDate);

    // ------------------------------------------------------------------------------------------------------------- the rules

    private async Task ApplyAsync(Employee employee, EmployeeInput input, IReadOnlyDictionary<string, string[]>? custom, CancellationToken ct)
    {
        var last = StaffScope.Text(input.LastName, Employee.NameLength, nameof(EmployeeInput.LastName))
                   ?? throw new BizException("required", "staff.Error.LastNameRequired") { Field = nameof(EmployeeInput.LastName) };
        var first = StaffScope.Text(input.FirstName, Employee.NameLength, nameof(EmployeeInput.FirstName)) ?? string.Empty;
        var email = StaffScope.Text(input.Email, Employee.EmailLength, nameof(EmployeeInput.Email));
        if (email is not null && (!email.Contains('@', StringComparison.Ordinal) || email.Contains(' ', StringComparison.Ordinal)))
        {
            throw new BizException("invalid", "staff.Error.EmailInvalid") { Field = nameof(EmployeeInput.Email) };
        }

        var position = StaffScope.Text(input.Position, Employee.TextLength, nameof(EmployeeInput.Position));
        var department = StaffScope.Text(input.Department, Employee.TextLength, nameof(EmployeeInput.Department));
        var hours = input.WeeklyHours ?? employee.WeeklyHours;
        if (hours is < 0 or > StaffRules.MaxWeeklyHours || decimal.Round(hours, 2) != hours)
        {
            throw new BizException("out_of_range", "staff.Error.WeeklyHours", StaffRules.MaxWeeklyHours) { Field = nameof(EmployeeInput.WeeklyHours) };
        }

        var vacation = input.VacationDays ?? employee.VacationDays;
        if (vacation is < 0 or > StaffRules.MaxVacationDays)
        {
            throw new BizException("out_of_range", "staff.Error.VacationDays", StaffRules.MaxVacationDays) { Field = nameof(EmployeeInput.VacationDays) };
        }

        var workdays = StaffRules.DefaultWorkdaysText;
        if (StaffScope.Clean(input.Workdays) is { } pattern)
        {
            workdays = StaffRules.TryParseWorkdays(pattern, out var days)
                ? StaffRules.FormatWorkdays(days)
                : throw new BizException("invalid", "staff.Error.Workdays") { Field = nameof(EmployeeInput.Workdays) };
        }

        if (input.EntryDate is { } entry && input.ExitDate is { } exit && exit < entry)
        {
            throw new BizException("exit_before_entry", "staff.Error.ExitBeforeEntry") { Field = nameof(EmployeeInput.ExitDate) };
        }

        if (input.PersonId is { } person && person != employee.PersonId)
        {
            if ((await _people.FindAsync([person], ct)).Count == 0)
            {
                throw new BizException("not_member", "staff.Error.NotMember") { Field = nameof(EmployeeInput.PersonId) };
            }

            if (await _scope.Db.Employee.AnyAsync(e => e.PersonId == person && e.Id != employee.Id, ct))
            {
                throw PersonTaken();
            }
        }

        var values = await _fields.ValidateAsync(StaffModule.EmployeeType, custom ?? CustomFieldJson.Read(input.CustomFields), employee.CustomValues, ct);
        if (!values.Succeeded)
        {
            throw new EmployeeFieldsException(values.Errors);
        }

        employee.FirstName = first;
        employee.LastName = last;
        employee.PersonId = input.PersonId;
        employee.Email = email;
        employee.Position = position;
        employee.Department = department;
        employee.EntryDate = input.EntryDate;
        employee.ExitDate = input.ExitDate;
        employee.WeeklyHours = hours;
        employee.Workdays = workdays;
        employee.VacationDays = vacation;
        employee.CustomValues = values.Json;
    }

    /// <summary>Saves; the unique index of the account says <c>person_taken</c> when two saves link one account at the same moment.</summary>
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await _scope.Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique
                                           && unique.ConstraintName?.Contains("PersonId", StringComparison.Ordinal) == true)
        {
            throw PersonTaken();
        }
    }

    private static BizException PersonTaken() => new("person_taken", "staff.Error.PersonTaken") { Field = nameof(EmployeeInput.PersonId) };

    private static void CheckYear(int year)
    {
        if (year is < 2000 or > 2100)
        {
            throw new BizException("invalid", "staff.Error.Year") { Field = "year" };
        }
    }

    /// <summary>The list with the departments of this company and its custom fields as filters.</summary>
    private async Task<ListSpec<Employee>> SpecAsync(CancellationToken ct)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return EmployeeList;
        }

        var today = await _scope.TodayAsync(ct);
        var departments = await DepartmentsAsync(ct);
        var language = _scope.Actor.Language;
        var list = EmployeeList with
        {
            Filters =
            [
                new FilterSpec<Employee>(
                    "state",
                    "staff.List.Filter.State",
                    [new FilterOptionDto("active", "staff.List.Filter.State.Active"), new FilterOptionDto("left", "staff.List.Filter.State.Left")],
                    (employees, value) => value == "left"
                        ? employees.Where(e => e.ExitDate != null && e.ExitDate < today)
                        : employees.Where(e => e.ExitDate == null || e.ExitDate >= today)),
                new FilterSpec<Employee>(
                    "department",
                    Kernel.Texts.Text.In(language, "staff.List.Filter.Department"),
                    [.. departments.Select(d => new FilterOptionDto(d, d))],
                    (employees, value) => employees.Where(e => e.Department == value)) { Literal = true },
            ],
        };
        return list.WithCustomFields(StaffModule.EmployeeType, e => e.CustomValues, await _fields.FiltersAsync(StaffModule.EmployeeType, ct));
    }

    private static System.Linq.Expressions.Expression<Func<Employee, EmployeeDto>> Projection(DateOnly today) => e =>
        new EmployeeDto(
            e.AppId,
            e.PersonnelNumber,
            e.FirstName,
            e.LastName,
            (e.FirstName + " " + e.LastName).Trim(),
            e.PersonId,
            e.Email,
            e.Position,
            e.Department,
            e.EntryDate,
            e.ExitDate,
            e.WeeklyHours,
            e.Workdays,
            e.VacationDays,
            e.Revision)
        {
            IsActive = e.ExitDate == null || e.ExitDate >= today,
            CustomFields = null,
            Created = e.CreateDate,
            Updated = e.UpdateDate,
        };

    /// <summary>The names of the accounts of <paramref name="rows"/> (one query).</summary>
    private async Task<IReadOnlyList<EmployeeDto>> WithPersonsAsync(IReadOnlyList<EmployeeDto> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.PersonId).OfType<long>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return rows;
        }

        var names = (await _people.FindAsync(ids, ct)).ToDictionary(p => p.PersonId, p => p.Name);
        return [.. rows.Select(r => r.PersonId is { } p && names.TryGetValue(p, out var name) ? r with { PersonName = name } : r)];
    }

    private async Task<EmployeeDto> ToDtoAsync(Employee e, CancellationToken ct)
    {
        var today = await _scope.TodayAsync(ct);
        var dto = new EmployeeDto(
            e.AppId,
            e.PersonnelNumber,
            e.FirstName,
            e.LastName,
            e.FullName,
            e.PersonId,
            e.Email,
            e.Position,
            e.Department,
            e.EntryDate,
            e.ExitDate,
            e.WeeklyHours,
            e.Workdays,
            e.VacationDays,
            e.Revision)
        {
            IsActive = e.ExitDate is null || e.ExitDate >= today,
            CustomFields = CustomFieldJson.Element(e.CustomValues),
            Created = e.CreateDate,
            Updated = e.UpdateDate,
        };
        return (await WithPersonsAsync([dto], ct))[0];
    }
}

/// <summary>The custom fields of an employee said no: every error by the key of its field (<c>cf.&lt;key&gt;</c> in a form).</summary>
public sealed class EmployeeFieldsException : BizException
{
    /// <summary>The errors by the key of the field; the first one is the exception's own code, text and field.</summary>
    public EmployeeFieldsException(IReadOnlyDictionary<string, CustomFieldError> errors)
        : base("invalid", First(errors).Value.TextKey, [.. First(errors).Value.Args])
    {
        Errors = errors;
        Field = "cf." + First(errors).Key;
    }

    /// <summary>The errors by the key of the field.</summary>
    public IReadOnlyDictionary<string, CustomFieldError> Errors { get; }

    private static KeyValuePair<string, CustomFieldError> First(IReadOnlyDictionary<string, CustomFieldError> errors) =>
        errors?.Count > 0 ? errors.First() : throw new ArgumentException("At least one error.", nameof(errors));
}
