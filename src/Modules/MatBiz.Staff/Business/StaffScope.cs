using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Staff.Data;
using MatBiz.Staff.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Staff.Business;

/// <summary>
/// What the services of the module share in one call: who acts and what they may see, "today" and "now" in the company's time zone (from the
/// host's clock, never the machine's), the employee of the one who acts, the holidays.
/// </summary>
internal sealed class StaffScope
{
    private readonly ICompanyReader _companies;
    private string? _timeZone;
    private long? _timeZoneFor;
    private Employee? _me;
    private bool _meLoaded;
    private (long? Person, long? Company) _meFor;

    internal StaffScope(IBizHost host, StaffDbContext db, ICompanyReader companies)
    {
        Host = host;
        Db = db;
        _companies = companies;
    }

    public IBizHost Host { get; }

    public StaffDbContext Db { get; }

    public BizActor Actor => Host.Actor;

    /// <summary>Stops a call without a company.</summary>
    public void RequireCompany()
    {
        if (Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }
    }

    /// <summary>The time zone of the company (the one of the actor without a company).</summary>
    public async Task<string> TimeZoneAsync(CancellationToken ct)
    {
        if (_timeZone is null || _timeZoneFor != Actor.CompanyId)
        {
            _timeZoneFor = Actor.CompanyId;
            _timeZone = Actor.TimeZone;
            if (Actor.CompanyId is not null)
            {
                var company = await _companies.CurrentAsync(ct);
                if (!string.IsNullOrWhiteSpace(company.TimeZone))
                {
                    _timeZone = company.TimeZone;
                }
            }
        }

        return _timeZone;
    }

    /// <summary>The clock of the company.</summary>
    public async Task<StaffClock> ClockAsync(CancellationToken ct) => new(Host.Clock.GetUtcNow(), HomeClock.Zone(await TimeZoneAsync(ct)));

    /// <summary>Now in the company's time zone.</summary>
    public async Task<DateTime> NowAsync(CancellationToken ct) => (await ClockAsync(ct)).Now;

    /// <summary>Today in the company's time zone.</summary>
    public async Task<DateOnly> TodayAsync(CancellationToken ct) => DateOnly.FromDateTime(await NowAsync(ct));

    /// <summary>The employee of the account that acts (tracked); null without a person or when it belongs to no employee.</summary>
    public async Task<Employee?> MeAsync(CancellationToken ct)
    {
        // a scope may act as several actors one after the other (RunAs): the cache holds for one person and company
        var key = (Actor.PersonId, Actor.CompanyId);
        if (!_meLoaded || _meFor != key)
        {
            _meFor = key;
            _me = Actor.PersonId is { } person && Actor.CompanyId is not null
                ? await Db.Employee.FirstOrDefaultAsync(e => e.PersonId == person, ct)
                : null;
            _meLoaded = true;
        }

        return _me;
    }

    /// <summary>Whether <paramref name="personId"/> is the account that acts and it may see its own data (<see cref="StaffModule.Self"/>).</summary>
    public bool IsOwn(long? personId) => personId is not null && personId == Actor.PersonId && Actor.Has(StaffModule.Self);

    /// <summary>Whether the one who acts may see <paramref name="employee"/>'s data: with <see cref="StaffModule.Read"/> or as the person.</summary>
    public bool MaySee(Employee employee) => Actor.Has(StaffModule.Read) || IsOwn(employee.PersonId);

    /// <summary>Stops a call about someone else's data without <see cref="StaffModule.Read"/>.</summary>
    public void DemandSee(Employee employee)
    {
        if (!MaySee(employee))
        {
            throw Forbidden();
        }
    }

    /// <summary>Stops a change of <paramref name="employee"/>'s data: one's own with <see cref="StaffModule.Self"/>, anybody's with <see cref="StaffModule.Manage"/>.</summary>
    public void DemandChange(Employee employee)
    {
        if (!Actor.Has(StaffModule.Manage) && !IsOwn(employee.PersonId))
        {
            throw Forbidden();
        }
    }

    /// <summary>The answer of a call the actor may not make.</summary>
    public static BizException Forbidden() => new(BizActor.ForbiddenCode, "kernel.Error.Forbidden");

    /// <summary>The employee with <paramref name="id"/> (tracked).</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<Employee> EmployeeAsync(Guid id, CancellationToken ct)
    {
        RequireCompany();
        return await Db.Employee.FirstOrDefaultAsync(e => e.AppId == id, ct)
               ?? throw new BizException("not_found", "staff.Error.EmployeeNotFound");
    }

    /// <summary>Holds <paramref name="employee"/> until the running transaction ends, read anew (<c>BizDbContext.LockAsync</c>).</summary>
    /// <exception cref="BizException"><c>not_found</c>: deleted in the meantime.</exception>
    public async Task LockAsync(Employee employee, CancellationToken ct)
    {
        if (!await Db.LockAsync(employee, ct))
        {
            throw new BizException("not_found", "staff.Error.EmployeeNotFound");
        }
    }

    /// <summary>The employee with <paramref name="id"/>, or the one of the actor without an id.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>, <c>no_person</c>, <c>no_employee</c>.</exception>
    public async Task<Employee> EmployeeOrMeAsync(Guid? id, CancellationToken ct)
    {
        if (id is { } given && given != Guid.Empty)
        {
            return await EmployeeAsync(given, ct);
        }

        RequireCompany();
        if (Actor.PersonId is null)
        {
            throw new BizException("no_person", "staff.Error.NoPerson");
        }

        return await MeAsync(ct) ?? throw new BizException("no_employee", "staff.Error.NoEmployee");
    }

    /// <summary>The holidays of the company from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public async Task<HashSet<DateOnly>> HolidaysAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. await Db.Holiday.AsNoTracking().Where(h => h.Date >= from && h.Date <= to).Select(h => h.Date).ToListAsync(ct)];

    /// <summary>The weekly pattern of an employee.</summary>
    public static IReadOnlyList<DayOfWeek> Workdays(Employee employee) => StaffRules.ParseWorkdays(employee.Workdays);

    /// <summary>A text trimmed; null when empty.</summary>
    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>A text trimmed and checked against its length; null when empty.</summary>
    /// <exception cref="BizException"><c>too_long</c> at <paramref name="field"/>.</exception>
    public static string? Text(string? text, int max, string field)
    {
        var clean = Clean(text);
        return clean is not null && clean.Length > max
            ? throw new BizException("too_long", "staff.Error.TooLong", max) { Field = field }
            : clean;
    }
}

/// <summary>What the queries of the module share.</summary>
internal static class StaffQueries
{
    /// <summary>
    /// The absences of employees who still exist: a deleted employee leaves theirs behind, and only a query that names the employee leaves them out
    /// (a count alone would not).
    /// </summary>
    public static IQueryable<Absence> OfCurrentEmployees(this IQueryable<Absence> absences) => absences.Where(a => a.Employee.UpdateState != UpdateState.Deleted);
}
