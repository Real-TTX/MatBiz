using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rental;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Lists;
using MatBiz.Rental.Data;
using MatBiz.Rental.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Rental.Business;

/// <summary>What can be rented out (E-12) for pages and API alike: the units with their prices, and what of them is free on which days.</summary>
public sealed class RentalUnitService
{
    /// <summary>The most days somebody can ask about at once.</summary>
    public const int MaxDays = 366;

    /// <summary>The units of a page of the calendar.</summary>
    public const int CalendarSize = 50;

    private readonly RentalScope _scope;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal RentalUnitService(RentalScope scope) => _scope = scope;

    private RentalDbContext Db => _scope.Db;

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct = default) => _scope.TodayAsync(ct);

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers, in the language of the one who acts.</summary>
    public Task<ListDefinitionDto> ListDefinitionAsync() => Task.FromResult(UnitList.Spec().Describe(_scope.Actor.Language));

    /// <summary>One page of the units.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<RentalUnitDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(RentalModule.Read);
        var page = await ListRunner.RunAsync(Db.RentalUnit.AsNoTracking(), request, UnitList.Spec(), u => u, ct);
        return new PageResult<RentalUnitDto>(await ToDtosAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>A unit; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<RentalUnitDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(RentalModule.Read);
        return await Db.RentalUnit.AsNoTracking().FirstOrDefaultAsync(u => u.AppId == id, ct) is { } unit ? (await ToDtosAsync([unit], ct))[0] : null;
    }

    private async Task<List<RentalUnitDto>> ToDtosAsync(IReadOnlyList<RentalUnit> units, CancellationToken ct)
    {
        var currency = (await _scope.CompanyAsync(ct)).Currency;
        var today = await _scope.TodayAsync(ct);
        var day = new RentalPeriod(today, today);
        var uses = (await RentalScope.UsesAsync(Db, [.. units.Select(u => u.Id)], day, today, null, ct)).ToLookup(u => u.UnitId, u => new RentalUse(u.Period, u.Quantity));
        return
        [
            .. units.Select(u => new RentalUnitDto
            {
                Id = u.AppId,
                Revision = u.Revision,
                Number = u.Number,
                Name = u.Name,
                ItemId = u.ItemId,
                ItemName = u.ItemName,
                SerialNumber = u.SerialNumber,
                Quantity = u.Quantity,
                OutOfService = u.OutOfService,
                DayPrice = u.DayPrice,
                WeekPrice = u.WeekPrice,
                MonthPrice = u.MonthPrice,
                Deposit = u.Deposit,
                Currency = currency,
                Condition = u.Condition,
                IsAvailable = u.IsAvailable,
                FreeToday = RentalRules.Free(u.Pieces, uses[u.Id], day),
                Notes = u.Notes,
                Created = u.CreateDate,
                Updated = u.UpdateDate,
            }),
        ];
    }

    /// <summary>What the stock says about the article of a unit; null without one, while the module stock is off, and for who may not read the stock.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<StockLevelDto?> StockAsync(RentalUnitDto unit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(unit);
        _scope.Demand(RentalModule.Read);
        return unit.ItemId is { } item && _scope.Levels.Available && _scope.Actor.Has(StockRights.Read) ? await _scope.Levels.LevelAsync(item, ct) : null;
    }

    /// <summary>What is free between two days, unit by unit, with the contracts that take the rest.</summary>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day.</param>
    /// <param name="search">Only units whose number, name or serial number has this; null for all.</param>
    /// <param name="page">The page, from 1.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>period</c>, <c>period_too_long</c>.</exception>
    public async Task<AvailabilityDto> AvailabilityAsync(DateOnly from, DateOnly to, string? search = null, int page = 1, CancellationToken ct = default)
    {
        _scope.Demand(RentalModule.Read);
        var period = Asked(from, to);
        var all = string.IsNullOrWhiteSpace(search) ? Db.RentalUnit.AsNoTracking() : UnitList.Search(Db.RentalUnit.AsNoTracking(), search.Trim());
        var total = await all.CountAsync(ct);
        var units = await all.OrderBy(u => u.Name).ThenBy(u => u.Id).Skip((Math.Clamp(page, 1, 10_000) - 1) * CalendarSize).Take(CalendarSize).ToListAsync(ct);
        var uses = (await RentalScope.UsesAsync(Db, [.. units.Select(u => u.Id)], period, await _scope.TodayAsync(ct), null, ct)).ToLookup(u => u.UnitId);
        return new AvailabilityDto(
            from,
            to,
            [
                .. units.Select(u => new UnitAvailabilityDto
                {
                    Id = u.AppId,
                    Number = u.Number,
                    Name = u.Name,
                    Quantity = u.Quantity,
                    OutOfService = u.OutOfService,
                    IsAvailable = u.IsAvailable,
                    Free = RentalRules.Free(u.Pieces, uses[u.Id].Select(x => new RentalUse(x.Period, x.Quantity)), period),
                    Uses =
                    [
                        .. uses[u.Id].Select(x => new UnitUseDto
                        {
                            ContractId = x.Contract,
                            ContractNumber = x.Number,
                            ContactName = x.ContactName,
                            FromDate = x.Period.From,
                            ToDate = x.Period.To,
                            Quantity = x.Quantity,
                            IsOut = x.IsOut,
                            IsLate = x.IsLate,
                        }),
                    ],
                }),
            ],
            total);
    }

    /// <summary>How many pieces of a unit are free on every day between two days.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>period</c>, <c>period_too_long</c>.</exception>
    public async Task<int> FreeAsync(Guid unitId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        _scope.Demand(RentalModule.Read);
        var period = Asked(from, to);
        var unit = await Db.RentalUnit.AsNoTracking().FirstOrDefaultAsync(u => u.AppId == unitId, ct) ?? throw RentalScope.NotFound();
        return RentalRules.Free(unit.Pieces, (await RentalScope.UsesAsync(Db, [unit.Id], period, await _scope.TodayAsync(ct), null, ct)).Select(u => new RentalUse(u.Period, u.Quantity)), period);
    }

    private static RentalPeriod Asked(DateOnly from, DateOnly to)
    {
        var period = new RentalPeriod(from, to);
        return RentalRules.Check(1, period) == RentalLineProblem.Period ? throw RentalScope.At("to", "period", "rental.Error.Period")
            : period.Days > MaxDays ? throw RentalScope.At("to", "period_too_long", "rental.Error.TooManyDays", MaxDays) : period;
    }

    // ------------------------------------------------------------------------------------------------------------- writing

    /// <summary>Makes a unit with the next number, or changes the one with <paramref name="id"/>. Contracts keep the prices they were made with.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>, <c>too_long</c>, <c>price</c>, <c>quantity</c>, <c>item_not_found</c>, <c>id_taken</c>.
    /// </exception>
    public async Task<RentalUnitDto> SaveAsync(RentalUnitInput input, Guid? id = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(RentalModule.Read, RentalModule.Units);
        Db.ChangeTracker.Clear();
        Guid saved;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            RentalUnit unit;
            if (id is { } known)
            {
                unit = await HoldAsync(known, ct);
                Db.ExpectRevision(unit, input.Revision);
            }
            else
            {
                unit = new RentalUnit { AppId = RentalScope.NewId(input.Id) };
                if (await Db.RentalUnit.AnyAsync(u => u.AppId == unit.AppId, ct))
                {
                    throw RentalScope.Taken();
                }
            }

            await ApplyAsync(unit, input, ct);
            if (id is null)
            {
                unit.Number = await _scope.Numbers.NextAsync(Db, RentalModule.UnitRange, await _scope.TodayAsync(ct), ct);
                Db.Add(unit);
            }

            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            saved = unit.AppId;
        }

        return await FindAsync(saved, ct) ?? throw RentalScope.NotFound();
    }

    private async Task<RentalUnit> HoldAsync(Guid id, CancellationToken ct) =>
        await Db.RentalUnit.FirstOrDefaultAsync(u => u.AppId == id, ct) is { } found && await Db.LockAsync(found, ct) ? found : throw RentalScope.NotFound();

    private async Task ApplyAsync(RentalUnit unit, RentalUnitInput input, CancellationToken ct)
    {
        var name = RentalScope.Clean(input.Name, RentalUnit.NameLength, nameof(input.Name)) ?? throw RentalScope.At(nameof(input.Name), "required", "rental.Error.NameRequired");
        var serial = RentalScope.Clean(input.SerialNumber, RentalUnit.SerialLength, nameof(input.SerialNumber));
        var condition = RentalScope.Clean(input.Condition, RentalUnit.ConditionLength, nameof(input.Condition));
        var notes = RentalScope.Clean(input.Notes, RentalUnit.TextLength, nameof(input.Notes));
        var day = RentalScope.Price(input.DayPrice, nameof(input.DayPrice)) ?? throw RentalScope.At(nameof(input.DayPrice), "required", "rental.Error.DayPriceRequired");
        var (week, month) = (RentalScope.Price(input.WeekPrice, nameof(input.WeekPrice)), RentalScope.Price(input.MonthPrice, nameof(input.MonthPrice)));
        var deposit = RentalScope.Price(input.Deposit, nameof(input.Deposit));
        if (input.Quantity is < 1 or > RentalRules.MaxQuantity)
        {
            throw RentalScope.At(nameof(input.Quantity), "quantity", "rental.Error.Quantity");
        }

        if (input.OutOfService < 0 || input.OutOfService > input.Quantity)
        {
            throw RentalScope.At(nameof(input.OutOfService), "quantity", "rental.Error.OutOfService");
        }

        if (input.ItemId is null)
        {
            (unit.ItemId, unit.ItemName) = (null, null);
        }
        else
        {
            var item = await _scope.Items.FindAsync(input.ItemId.Value, ct);
            if (input.ItemId != unit.ItemId)
            {
                _scope.Actor.Demand(RentalScope.ReadItems);
                unit.ItemId = item?.AppId ?? throw RentalScope.At(nameof(input.ItemId), "item_not_found", "rental.Error.ItemNotFound");
            }

            // an article that is gone keeps the name it had
            unit.ItemName = item is null ? unit.ItemName : RentalScope.Cut(item.Number + " \u00b7 " + item.Name, 500);
        }

        (unit.Name, unit.SerialNumber, unit.Condition, unit.Notes) = (name, serial, condition, notes);
        (unit.Quantity, unit.OutOfService, unit.IsAvailable) = (input.Quantity, input.OutOfService, input.IsAvailable);
        (unit.DayPrice, unit.WeekPrice, unit.MonthPrice, unit.Deposit) = (day, week, month, deposit);
    }

    /// <summary>Deletes a unit that is on no contract.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>unit_used</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(RentalModule.Read, RentalModule.Units);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var unit = await HoldAsync(id, ct);
        Db.ExpectRevision(unit, revision);
        if (await Db.RentalLine.AnyAsync(l => l.UnitId == unit.Id, ct))
        {
            throw new BizException("unit_used", "rental.Error.UnitUsed");
        }

        unit.UpdateState = UpdateState.Deleted;
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
