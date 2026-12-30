using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Stock;
using MatBiz.Pricelists.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pricelists.Business;

/// <summary>
/// The storage bins of the locations and which item lies where (E-15): a help to find goods, no stock of its own. The locations are those of the module stock; while it
/// is off there are no bins (<c>module_off</c>), and what was stored is there again when it comes back. Every change holds the bins of the company first.
/// </summary>
public sealed class BinService
{
    private readonly PricelistsScope _scope;

    internal BinService(PricelistsScope scope)
    {
        _scope = scope;
    }

    /// <summary>Whether there are bins: the module stock is on.</summary>
    public bool Available => _scope.Stock.Available;

    /// <summary>Whether the actor may change bins.</summary>
    public bool CanWrite => Available && _scope.Actor.Has(PricelistRights.Bins);

    /// <summary>What the list of the bins offers (K-12), with the locations as a filter.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) =>
        BinList.Definition(_scope.Actor.Language, Available ? await _scope.Stock.LocationsAsync(ct) : []);

    /// <summary>The locations bins can be in.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_off</c>.</exception>
    public async Task<IReadOnlyList<LocationDto>> LocationsAsync(CancellationToken ct = default)
    {
        Demand(PricelistRights.Read);
        return await _scope.Stock.LocationsAsync(ct);
    }

    /// <summary>A page of the bins, by short name.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_off</c>.</exception>
    public async Task<PageResult<BinDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Demand(PricelistRights.Read);
        return BinList.Page(await DtosAsync(_scope.Db.Bin, ct), request);
    }

    /// <summary>The bins of a location in use, by short name: what an item can get.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_off</c>.</exception>
    public async Task<IReadOnlyList<BinDto>> OfLocationAsync(Guid locationId, CancellationToken ct = default)
    {
        Demand(PricelistRights.Read);
        return [.. (await DtosAsync(_scope.Db.Bin.Where(b => b.LocationId == locationId && b.IsActive), ct)).OrderBy(b => b.Code, StringComparer.Ordinal)];
    }

    /// <summary>A bin; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_off</c>.</exception>
    public async Task<BinDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        Demand(PricelistRights.Read);
        return (await DtosAsync(_scope.Db.Bin.Where(b => b.AppId == id), ct)).FirstOrDefault();
    }

    /// <summary>The bins with <paramref name="ids"/> (K-16); empty while there are none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<BinDto>> ManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _scope.Demand(PricelistRights.Read);
        return Available ? await DtosAsync(_scope.Db.Bin.Where(b => ids.Contains(b.AppId)), ct) : [];
    }

    /// <summary>Creates or changes a bin: with the id of a stored one that one, else a new one. A stored bin keeps its location, for items lie there.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_off</c>, <c>required</c>, <c>too_long</c>, <c>unknown_location</c>, <c>code_exists</c>,
    /// <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task<BinDto> SaveAsync(BinInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Demand(PricelistRights.Bins);
        var code = PricelistError.Need(input.Code, Bin.CodeLength, nameof(BinInput.Code), "pricelists.Error.BinCodeRequired");
        var name = PricelistError.Clean(input.Name, Bin.NameLength, nameof(BinInput.Name));
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<Bin>(ct);
        var bin = input.Id is { } known ? await db.Bin.FirstOrDefaultAsync(b => b.AppId == known, ct) : null;
        var locations = await _scope.Stock.LocationsAsync(ct);
        if (bin is null)
        {
            if (input.Revision is > 0)
            {
                throw PricelistError.BinNotFound();
            }

            if (locations.All(l => l.Id != input.LocationId))
            {
                throw PricelistError.Of("unknown_location", "pricelists.Error.LocationUnknown", nameof(BinInput.LocationId));
            }

            bin = new Bin { AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(), LocationId = input.LocationId };
            db.Bin.Add(bin);
        }
        else if (locations.All(l => l.Id != bin.LocationId))
        {
            // its location is out of use: nobody sees the bin until it comes back
            throw PricelistError.BinNotFound();
        }
        else
        {
            db.ExpectRevision(bin, input.Revision);
        }

#pragma warning disable CA1304, CA1311, CA1862 // translated to lower() in the database
        if (await db.Bin.AnyAsync(b => b.LocationId == bin.LocationId && b.AppId != bin.AppId && b.Code.ToLower() == code.ToLower(), ct))
#pragma warning restore CA1304, CA1311, CA1862
        {
            throw PricelistError.Of("code_exists", "pricelists.Error.BinExists", nameof(BinInput.Code), code);
        }

        (bin.Code, bin.Name, bin.IsActive) = (code, name, input.IsActive ?? (bin.Id == 0 || bin.IsActive));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await DtosAsync(db.Bin.Where(b => b.AppId == bin.AppId), ct)).Single();
    }

    /// <summary>Deletes a bin nothing lies in.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_off</c>, <c>not_found</c>, <c>bin_in_use</c>, <c>conflict</c>.</exception>
    public async Task RemoveAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        Demand(PricelistRights.Bins);
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<Bin>(ct);
        var bin = await db.Bin.FirstOrDefaultAsync(b => b.AppId == id, ct) ?? throw PricelistError.BinNotFound();
        db.ExpectRevision(bin, revision);
        if (await db.ItemBin.AnyAsync(i => i.BinId == bin.Id, ct))
        {
            throw PricelistError.Of("bin_in_use", "pricelists.Error.BinInUse", null);
        }

        db.Bin.Remove(bin);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Puts an item into a bin of a location, or with <paramref name="binId"/> null out of it. An item has at most one bin in a location: another one takes the place of
    /// the one before.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_off</c>, <c>not_found</c>: the item; <c>unknown_location</c>, <c>unknown_bin</c>: not in this
    /// location or not in use; <c>conflict</c>.</exception>
    public async Task<ItemBinDto> AssignAsync(Guid itemId, Guid locationId, Guid? binId, long? revision = null, CancellationToken ct = default)
    {
        Demand(PricelistRights.Bins);
        await DemandGoodsAsync(itemId, ct);
        if ((await _scope.Stock.LocationsAsync(ct)).All(l => l.Id != locationId))
        {
            throw PricelistError.Of("unknown_location", "pricelists.Error.LocationUnknown", null);
        }

        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<Bin>(ct);
        var place = await db.ItemBin.Include(i => i.Bin).FirstOrDefaultAsync(i => i.ItemId == itemId && i.LocationId == locationId, ct);
        if ((place?.Revision ?? 0) is var stored && revision is { } seen && seen != stored)
        {
            throw new BizConflictException(stored);
        }

        var bin = binId is null ? null : await db.Bin.FirstOrDefaultAsync(b => b.AppId == binId && b.LocationId == locationId, ct);
        if (binId is not null && (bin is null || (!bin.IsActive && bin.Id != place?.BinId)))
        {
            throw PricelistError.Of("unknown_bin", "pricelists.Error.BinUnknown", nameof(ItemBinInput.BinId));
        }

        if (place?.Bin is { } before && before.Id != bin?.Id)
        {
            db.ShowAnew(before);
        }

        if (bin is null)
        {
            if (place is not null)
            {
                db.ItemBin.Remove(place);
            }
        }
        else
        {
            if (place is null)
            {
                place = new ItemBin { ItemId = itemId, LocationId = locationId };
                db.ItemBin.Add(place);
            }

            if (place.BinId != bin.Id)
            {
                (place.BinId, place.Bin, place.BinCode) = (bin.Id, bin, bin.Code);
                db.ShowAnew(bin);
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await PlacesAsync(itemId, ct)).Single(p => p.LocationId == locationId);
    }

    /// <summary>Where an item lies: one row for every location, also those without a bin.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_off</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<ItemBinDto>> ForItemAsync(Guid itemId, CancellationToken ct = default)
    {
        Demand(PricelistRights.Read);
        await DemandGoodsAsync(itemId, ct);
        return await PlacesAsync(itemId, ct);
    }

    /// <summary>Forgets an item that is gone. As the system of the company, also while the module stock is off.</summary>
    internal async Task ForgetAsync(Guid itemId, CancellationToken ct)
    {
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<Bin>(ct);
        var places = await db.ItemBin.Include(i => i.Bin).Where(i => i.ItemId == itemId).ToListAsync(ct);
        foreach (var place in places)
        {
            db.ShowAnew(place.Bin!);
        }

        db.ItemBin.RemoveRange(places);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Demand(string right)
    {
        _scope.Demand(right);
        if (!Available)
        {
            throw new BizException("module_off", "modules.Error.Off");
        }
    }

    /// <summary>Only goods lie somewhere.</summary>
    private async Task DemandGoodsAsync(Guid item, CancellationToken ct)
    {
        if (await _scope.Items.FindAsync(item, ct) is not { Kind: ItemKind.Goods })
        {
            throw PricelistError.ItemNotFound();
        }
    }

    private async Task<IReadOnlyList<ItemBinDto>> PlacesAsync(Guid itemId, CancellationToken ct)
    {
        var places = await _scope.Db.ItemBin.AsNoTracking().Where(i => i.ItemId == itemId).Select(i => new { i.LocationId, i.Revision, Bin = i.Bin! }).ToDictionaryAsync(i => i.LocationId, ct);
        return
        [
            .. (await _scope.Stock.LocationsAsync(ct)).Where(l => l.IsActive || places.ContainsKey(l.Id)).Select(l => places.GetValueOrDefault(l.Id) is { } place
                ? new ItemBinDto { ItemId = itemId, LocationId = l.Id, LocationName = l.Name, BinId = place.Bin.AppId, BinCode = place.Bin.Code, BinName = place.Bin.Name, Revision = place.Revision }
                : new ItemBinDto { ItemId = itemId, LocationId = l.Id, LocationName = l.Name }),
        ];
    }

    /// <summary>The bins with the names of their locations; without those whose location is gone.</summary>
    private async Task<IReadOnlyList<BinDto>> DtosAsync(IQueryable<Bin> bins, CancellationToken ct)
    {
        var locations = (await _scope.Stock.LocationsAsync(ct)).ToDictionary(l => l.Id);
        var places = _scope.Db.ItemBin;
        var found = await bins.AsNoTracking().OrderBy(b => b.Id)
            .Select(b => new BinDto
            {
                Id = b.AppId, LocationId = b.LocationId, Code = b.Code, Name = b.Name, IsActive = b.IsActive, Items = places.Count(i => i.BinId == b.Id), Revision = b.Revision,
            })
            .ToListAsync(ct);
        return [.. found.Where(b => locations.ContainsKey(b.LocationId)).Select(b => b with { LocationName = locations[b.LocationId].Name })];
    }
}
