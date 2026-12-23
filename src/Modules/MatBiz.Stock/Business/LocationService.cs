using MatBiz.Contracts;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Data;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>
/// The locations of the actor's company (W-01): a code and a name, exactly one of them the default one. The first (<c>HL</c>) is made by the first
/// booking when nobody made one. A location where something was booked is only taken out of use, and only once it is empty.
/// </summary>
public sealed class LocationService
{
    /// <summary>The code of the location the first booking makes.</summary>
    public const string FirstCode = "HL";

    private readonly StockContext _context;

    internal LocationService(StockContext context)
    {
        _context = context;
    }

    /// <summary>Whether the actor may change locations.</summary>
    public bool CanManage => _context.Actor.Has(StockModule.Manage);

    /// <summary>The locations, the default one first, then those in use by name; without <paramref name="all"/> only those in use.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<LocationDto>> ListAsync(bool all = false, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Read);
        return await ReadAsync(null, all, ct);
    }

    /// <summary>One location; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<LocationDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Read);
        return (await ReadAsync([id], all: true, ct)).FirstOrDefault();
    }

    /// <summary>
    /// Creates (<see cref="LocationInput.Id"/> null, or with <paramref name="create"/> the id the client chose) or changes a location. The first one
    /// is the default one; making another the default takes it from the one before.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>invalid_code</c>, <c>too_long</c>, <c>code_taken</c>,
    /// <c>default_required</c>, <c>location_in_use</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task<LocationDto> SaveAsync(LocationInput input, bool create = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(StockModule.Manage);
        var db = _context.Db;
        var code = Code(input.Code);
        var name = StockError.Clean(input.Name, Location.NameLength, nameof(LocationInput.Name))
                   ?? throw StockError.Of("required", "stock.Error.NameRequired", nameof(LocationInput.Name));
        var address = StockError.Clean(input.Address, Location.AddressLength, nameof(LocationInput.Address));

        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<Location>(ct);
        await _context.Sql.HoldLocationsAsync(ct);
        var all = await db.Location.ToListAsync(ct);
        Location location;
        if (input.Id is { } id && !create)
        {
            location = all.FirstOrDefault(l => l.AppId == id) ?? throw new BizException("not_found", "stock.Error.LocationNotFound");
            db.ExpectRevision(location, input.Revision);
        }
        else
        {
            location = new Location { AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7() };
        }

        if (all.Any(l => l != location && l.Code == code))
        {
            throw StockError.Of("code_taken", "stock.Error.CodeTaken", nameof(LocationInput.Code), code);
        }

        var before = all.FirstOrDefault(l => l.IsDefault && l != location);
        var isDefault = input.IsDefault == true || location.IsDefault || before is null;
        var isActive = input.IsActive ?? location.IsActive;
        if (!isActive && isDefault)
        {
            throw StockError.Of("default_required", "stock.Error.DefaultActive", nameof(LocationInput.IsActive));
        }

        if (!isActive && location.IsActive && location.Id != 0)
        {
            await RequireEmptyAsync(location, nameof(LocationInput.IsActive), ct);
        }

        if (isDefault && before is not null)
        {
            // first the old one: the index allows one default at a time
            before.IsDefault = false;
            await db.SaveChangesAsync(ct);
        }

        (location.Code, location.Name, location.Address, location.IsDefault, location.IsActive) = (code, name, address, isDefault, isActive);
        if (location.Id == 0)
        {
            db.Location.Add(location);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ReadAsync([location.AppId], all: true, ct))[0];
    }

    /// <summary>Deletes a location where nothing was ever booked. The default one stays, and so does one with movements: that is taken out of use.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>default_required</c>, <c>location_in_use</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Manage);
        var db = _context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<Location>(ct);
        await _context.Sql.HoldLocationsAsync(ct);
        var location = await db.Location.FirstOrDefaultAsync(l => l.AppId == id, ct) ?? throw new BizException("not_found", "stock.Error.LocationNotFound");
        db.ExpectRevision(location, revision);
        if (location.IsDefault)
        {
            throw StockError.Of("default_required", "stock.Error.DefaultDelete", null, location.Name);
        }

        if (await db.StockMovement.AnyAsync(m => m.LocationId == location.Id, ct) || await db.Stocktake.AnyAsync(t => t.LocationId == location.Id && t.Status == StocktakeStatus.Posted, ct))
        {
            throw StockError.Of("location_in_use", "stock.Error.LocationHasMovements", null, location.Name);
        }

        await RequireEmptyAsync(location, null, ct);

        // what a cancelled order leaves: a stock of nothing
        db.StockLevel.RemoveRange(await db.StockLevel.Where(l => l.LocationId == location.Id).ToListAsync(ct));
        db.Location.Remove(location);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>The locations by id (null: every one), the default one first, for whoever may read them already.</summary>
    internal async Task<IReadOnlyList<LocationDto>> ReadAsync(IReadOnlyCollection<Guid>? ids, bool all, CancellationToken ct)
    {
        var db = _context.Db;
        var query = db.Location.AsNoTracking();
        if (ids is not null)
        {
            query = query.Where(l => ids.Contains(l.AppId));
        }

        if (!all)
        {
            query = query.Where(l => l.IsActive);
        }

        var locations = await query
            .OrderByDescending(l => l.IsDefault).ThenByDescending(l => l.IsActive).ThenBy(l => l.Name).ThenBy(l => l.Id)
            .Select(l => new LocationDto
            {
                Id = l.AppId,
                Code = l.Code,
                Name = l.Name,
                Address = l.Address,
                IsDefault = l.IsDefault,
                IsActive = l.IsActive,
                HasMovements = db.StockMovement.Any(m => m.LocationId == l.Id),
                Revision = l.Revision,
            })
            .ToListAsync(ct);
        var shown = locations.Select(l => l.Id).ToList();
        var there = await db.StockLevel.AsNoTracking().Where(s => s.Quantity != 0 && shown.Contains(s.Location!.AppId)).Select(s => new { s.Location!.AppId, s.ItemId }).ToListAsync(ct);
        var counted = await CountedAsync(there.Select(s => s.ItemId), ct);
        var items = there.Where(s => counted.Contains(s.ItemId)).CountBy(s => s.AppId).ToDictionary();
        return [.. locations.Select(l => l with { Items = items.GetValueOrDefault(l.Id) })];
    }

    /// <summary>
    /// Those of <paramref name="items"/> the stock counts. What lies in the books of an item that was deleted, or is no longer counted, is no stock any
    /// more: nobody sees it and nobody could book it out.
    /// </summary>
    private async Task<IReadOnlySet<Guid>> CountedAsync(IEnumerable<Guid> items, CancellationToken ct) =>
        (await _context.Items.FindManyAsync([.. items.Distinct()], ct)).Where(i => i.TracksStock).Select(i => i.AppId).ToHashSet();

    /// <summary>A location with goods, reservations or an open stocktake stays in use.</summary>
    private async Task RequireEmptyAsync(Location location, string? field, CancellationToken ct)
    {
        var db = _context.Db;
        var there = await db.StockLevel.AsNoTracking().Where(s => s.LocationId == location.Id && s.Quantity != 0).Select(s => s.ItemId).ToListAsync(ct);
        if ((await CountedAsync(there, ct)).Count > 0
            || await db.StockReservation.AnyAsync(r => r.LocationId == location.Id, ct))
        {
            throw StockError.Of("location_in_use", "stock.Error.LocationNotEmpty", field, location.Name);
        }

        if (await db.Stocktake.AnyAsync(s => s.LocationId == location.Id && s.Status == StocktakeStatus.Open, ct))
        {
            throw StockError.Of("location_in_use", "stock.Error.LocationCounted", field, location.Name);
        }
    }

    private static string Code(string? text)
    {
        var code = StockError.Clean(text)?.ToUpperInvariant() ?? throw StockError.Of("required", "stock.Error.CodeRequired", nameof(LocationInput.Code));
        return code.Length <= Location.CodeLength && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? code
            : throw StockError.Of("invalid_code", "stock.Error.CodeInvalid", nameof(LocationInput.Code));
    }
}

/// <summary>The locations for <c>GET changes</c> (K-16): the DTO of <c>GET stock/locations</c>.</summary>
internal sealed class LocationChangeRecords(LocationService locations) : Kernel.Client.IChangeRecords
{
    public string RecordType => StockModule.LocationType;

    public string? ReadPermission => StockModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await locations.ReadAsync(ids, all: true, ct)).ToDictionary(l => l.Id, l => (object)l);
}
