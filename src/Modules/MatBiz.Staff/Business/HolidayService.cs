using MatBiz.Contracts;
using MatBiz.Contracts.Staff;
using MatBiz.Staff.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Staff.Business;

/// <summary>
/// The holidays of the company (E-13): a list of days with a name, kept by hand or copied from one year to another; no calculation per state.
/// Every member with a right of the module sees them; changing needs <see cref="StaffModule.Manage"/>. A holiday is no working day: it counts in
/// no absence and in no target.
/// </summary>
public sealed class HolidayService
{
    private readonly StaffScope _scope;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal HolidayService(StaffScope scope) => _scope = scope;

    /// <summary>The holidays of <paramref name="year"/>, by date.</summary>
    /// <exception cref="BizException"><c>forbidden</c> without any right of the module.</exception>
    public async Task<IReadOnlyList<HolidayDto>> ListAsync(int year, CancellationToken ct = default)
    {
        DemandAny();
        if (_scope.Actor.CompanyId is null || year is < 1 or > 9998)
        {
            return [];
        }

        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        return await _scope.Db.Holiday.AsNoTracking().Where(h => h.Date >= first && h.Date <= last).OrderBy(h => h.Date)
            .Select(h => new HolidayDto(h.AppId, h.Date, h.Name, h.Revision)).ToListAsync(ct);
    }

    /// <summary>One holiday; null when there is none.</summary>
    public async Task<HolidayDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        DemandAny();
        if (_scope.Actor.CompanyId is null)
        {
            return null;
        }

        return await _scope.Db.Holiday.AsNoTracking().Where(h => h.AppId == id).Select(h => new HolidayDto(h.AppId, h.Date, h.Name, h.Revision)).FirstOrDefaultAsync(ct);
    }

    /// <summary>Adds a holiday, or changes the one with <see cref="HolidayInput.Id"/>; one per day.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>too_long</c>, <c>date_taken</c>.</exception>
    public async Task<HolidayDto> SaveAsync(HolidayInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.RequireCompany();
        _scope.Actor.Demand(StaffModule.Manage);
        var name = StaffScope.Text(input.Name, Holiday.NameLength, nameof(HolidayInput.Name))
                   ?? throw new BizException("required", "staff.Error.HolidayNameRequired") { Field = nameof(HolidayInput.Name) };
        if (input.Date == default)
        {
            throw new BizException("required", "staff.Error.DateRequired") { Field = nameof(HolidayInput.Date) };
        }

        var holiday = input.Id is { } id && id != Guid.Empty ? await _scope.Db.Holiday.FirstOrDefaultAsync(h => h.AppId == id, ct) : null;
        var self = holiday?.Id ?? -1;
        if (await _scope.Db.Holiday.AnyAsync(h => h.Date == input.Date && h.Id != self, ct))
        {
            throw DateTaken();
        }

        if (holiday is null)
        {
            holiday = new Holiday { AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7() };
            _scope.Db.Holiday.Add(holiday);
        }

        holiday.Date = input.Date;
        holiday.Name = name;
        try
        {
            await _scope.Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw DateTaken();
        }

        return new HolidayDto(holiday.AppId, holiday.Date, holiday.Name, holiday.Revision);
    }

    /// <summary>Removes a holiday (softly).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        _scope.RequireCompany();
        _scope.Actor.Demand(StaffModule.Manage);
        var holiday = await _scope.Db.Holiday.FirstOrDefaultAsync(h => h.AppId == id, ct) ?? throw new BizException("not_found", "staff.Error.HolidayNotFound");
        _scope.Db.Holiday.Remove(holiday);
        await _scope.Db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Copies the holidays of <paramref name="from"/> to the same days of <paramref name="to"/>: a day that has one already keeps it, the 29th of
    /// February is left out in a year without it. Returns how many were added.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>invalid</c> (the same year, or a year outside 2000 to 2100).</exception>
    public async Task<int> CopyYearAsync(int from, int to, CancellationToken ct = default)
    {
        _scope.RequireCompany();
        _scope.Actor.Demand(StaffModule.Manage);
        if (from == to || from is < 2000 or > 2100 || to is < 2000 or > 2100)
        {
            throw new BizException("invalid", "staff.Error.CopyYear") { Field = "to" };
        }

        var source = await ListAsync(from, ct);
        var taken = (await ListAsync(to, ct)).Select(h => h.Date).ToHashSet();
        var added = 0;
        foreach (var holiday in source)
        {
            if (holiday.Date.Month == 2 && holiday.Date.Day == 29 && !DateTime.IsLeapYear(to))
            {
                continue;
            }

            var day = new DateOnly(to, holiday.Date.Month, holiday.Date.Day);
            if (taken.Add(day))
            {
                _scope.Db.Holiday.Add(new Holiday { Date = day, Name = holiday.Name });
                added++;
            }
        }

        await _scope.Db.SaveChangesAsync(ct);
        return added;
    }

    private void DemandAny()
    {
        var actor = _scope.Actor;
        if (!actor.Has(StaffModule.Self) && !actor.Has(StaffModule.Read) && !actor.Has(StaffModule.Manage) && !actor.Has(StaffModule.Approve))
        {
            throw StaffScope.Forbidden();
        }
    }

    private static BizException DateTaken() => new("date_taken", "staff.Error.DateTaken") { Field = nameof(HolidayInput.Date) };
}
