using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Used;
using MatBiz.Domain;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pos.Business;

/// <summary>The tills and their quick keys.</summary>
public sealed class RegisterService
{
    /// <summary>The most quick keys of a till.</summary>
    public const int MostKeys = 200;

    private readonly PosScope _scope;

    internal RegisterService(PosScope scope) => _scope = scope;

    private Data.PosDbContext Db => _scope.Db;

    /// <summary>The tills, those in use first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<PosRegisterDto>> ListAsync(CancellationToken ct = default)
    {
        DemandAny();
        return await LoadAsync(Db.Register.OrderByDescending(r => r.IsActive).ThenBy(r => r.Name).ThenBy(r => r.Id), ct);
    }

    /// <summary>A till; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PosRegisterDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        DemandAny();
        return (await LoadAsync(Db.Register.Where(r => r.AppId == id), ct)).FirstOrDefault();
    }

    /// <summary>The locations goods can leave from, for whoever sets up a till; empty while the stock is off.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyDictionary<Guid, string>> LocationsAsync(CancellationToken ct = default)
    {
        _scope.Demand(PosRights.Manage);
        return await _scope.LocationsAsync(ct);
    }

    /// <summary>
    /// Creates or changes a till. A new one with an id of the caller is created once: the same call again answers with it. <paramref name="create"/> says whether an unknown id is
    /// a new till. A till is switched off, never deleted.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>required</c>, <c>too_long</c>, <c>unknown_location</c>, <c>shift_open</c>, <c>code_taken</c>, <c>id_taken</c>, <c>conflict</c>.
    /// </exception>
    public async Task<PosRegisterDto> SaveAsync(PosRegisterInput input, long? revision = null, bool create = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PosRights.Manage);
        var name = PosScope.Clean(input.Name, Register.NameLength, nameof(input.Name)) ?? throw PosScope.At("required", "pos.Error.NameRequired", nameof(input.Name));
        var code = PosScope.Clean(input.Code, Register.CodeLength, nameof(input.Code)) ?? throw PosScope.At("required", "pos.Error.CodeRequired", nameof(input.Code));
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var register = input.Id is { } id ? await Db.Register.FirstOrDefaultAsync(r => r.AppId == id, ct) : null;
            if (register is null)
            {
                if (input.Id is not null && !create)
                {
                    throw NotFound();
                }

                Db.Add(register = new Register { AppId = input.Id ?? Guid.CreateVersion7() });
            }
            else if (create)
            {
                return (await FindSavedAsync(register.AppId, ct))!;
            }
            else
            {
                await Db.LockAsync(register, ct);
                Db.ExpectRevision(register, revision);
                if (!input.IsActive && register.IsActive && await Db.Shift.AnyAsync(s => s.RegisterId == register.Id && s.State == TillShiftState.Open, ct))
                {
                    throw PosScope.At("shift_open", "pos.Error.RegisterInUse", nameof(input.IsActive));
                }
            }

            // a location somebody chose before stays while the stock is off
            if (input.LocationId != register.LocationAppId && input.LocationId is { } location && !(await _scope.LocationsAsync(ct)).ContainsKey(location))
            {
                throw PosScope.At("unknown_location", "pos.Error.Location", nameof(input.LocationId));
            }

            (register.Name, register.Code, register.LocationAppId, register.IsActive) = (name, code, input.LocationId, input.IsActive);
            try
            {
                await Db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return (await FindSavedAsync(register.AppId, ct))!;
            }
            catch (DbUpdateException ex) when (PosScope.Taken(ex) is { } index)
            {
                Db.ChangeTracker.Clear();
                if (index == Data.PosDbContext.CodeIndex)
                {
                    throw PosScope.At("code_taken", "pos.Error.CodeTaken", nameof(input.Code), code);
                }
            }
            catch (BizException ex) when (create && ex.Code == "id_taken")
            {
                Db.ChangeTracker.Clear();
            }
        }

        // the same call at the same moment was first; an id of another company is nobody's business
        return await FindSavedAsync(input.Id ?? Guid.Empty, ct) ?? throw PosScope.At("id_taken", "pos.Error.IdTaken", nameof(input.Id));
    }

    // ------------------------------------------------------------------------------------------------------------- quick keys

    /// <summary>The quick keys of a till: its own and those of every till, by group and place.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<PosKeyDto>> KeysAsync(Guid registerId, CancellationToken ct = default)
    {
        DemandAny();
        var register = await Db.Register.AsNoTracking().FirstOrDefaultAsync(r => r.AppId == registerId, ct) ?? throw NotFound();
        var rows = await Keys(register.Id).AsNoTracking().OrderBy(k => k.SortOrder).ThenBy(k => k.Id).ToListAsync(ct);
        var items = await _scope.ItemsAsync(rows.Select(k => k.ItemAppId), ct);
        var used = await UsedAsync([.. items.Keys], ct);
        var prices = await PricesAsync(items.Keys, ct);

        // the groups in the order of their first key
        var groups = rows.Select(k => k.Group ?? string.Empty).Distinct(StringComparer.OrdinalIgnoreCase).Select((g, i) => (g, i)).ToDictionary(x => x.g, x => x.i, StringComparer.OrdinalIgnoreCase);
        return
        [
            .. rows.OrderBy(k => groups[k.Group ?? string.Empty]).ThenBy(k => k.SortOrder).ThenBy(k => k.Id).Select(k =>
            {
                var item = items.GetValueOrDefault(k.ItemAppId);
                return new PosKeyDto
                {
                    Id = k.AppId,
                    ItemId = k.ItemAppId,
                    Label = k.Label ?? item?.Name ?? Text.In(_scope.Actor.Language, "pos.Key.Gone"),
                    OwnLabel = k.Label,
                    Group = k.Group,
                    SortOrder = k.SortOrder,
                    EveryRegister = k.RegisterId is null,
                    ItemNumber = item?.Number,
                    ItemName = item?.Name,
                    Price = prices.GetValueOrDefault(k.ItemAppId),
                    IsSellable = item?.Status == ItemStatus.Active && !used.Contains(k.ItemAppId),
                    ImageFileId = item?.MainImageFileId,
                };
            }),
        ];
    }

    /// <summary>
    /// Replaces the quick keys of a till: those not named are gone, also the ones every till had. Calling it again changes nothing.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>unknown_item</c>, <c>too_long</c>, <c>too_many</c>, <c>conflict</c>.</exception>
    public async Task<IReadOnlyList<PosKeyDto>> SaveKeysAsync(Guid registerId, PosKeysInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PosRights.Manage);
        var wanted = (input.Keys ?? []).Select(k => (
            Key: k,
            Label: PosScope.Clean(k.Label, QuickKey.LabelLength, nameof(k.Label)),
            Group: PosScope.Clean(k.Group, QuickKey.LabelLength, nameof(k.Group)))).ToList();
        if (wanted.Count > MostKeys)
        {
            throw PosScope.At("too_many", "pos.Error.TooManyKeys", nameof(input.Keys), MostKeys);
        }

        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            // the keys of every till belong to all of them
            await Db.LockAllAsync<QuickKey>(ct);
            var register = await Db.Register.FirstOrDefaultAsync(r => r.AppId == registerId, ct) ?? throw NotFound();
            await Db.LockAsync(register, ct);
            Db.ExpectRevision(register, input.Revision);
            var rows = await Keys(register.Id).ToListAsync(ct);
            var known = await _scope.ItemsAsync(wanted.Select(w => w.Key.ItemId), ct);
            var kept = new HashSet<long>();
            foreach (var (key, label, group) in wanted)
            {
                // an item that is gone may stay on its key, a new key needs one
                var row = rows.Find(r => key.Id is { } id && r.AppId == id && !kept.Contains(r.Id));
                if (!known.ContainsKey(key.ItemId) && row?.ItemAppId != key.ItemId)
                {
                    throw PosScope.At("unknown_item", "pos.Error.ItemUnknown", nameof(key.ItemId));
                }

                if (row is null)
                {
                    Db.Add(row = new QuickKey { AppId = Guid.CreateVersion7() });
                }
                else
                {
                    kept.Add(row.Id);
                }

                (row.RegisterId, row.ItemAppId, row.Label, row.Group, row.SortOrder) = (key.EveryRegister ? null : register.Id, key.ItemId, label, group, key.SortOrder);
            }

            Db.RemoveRange(rows.Where(r => !kept.Contains(r.Id)));
            Db.ShowAnew(register);
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await KeysAsync(registerId, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- inside the module

    /// <summary>The first till of a company that has none.</summary>
    internal async Task EnsureFirstAsync(CancellationToken ct)
    {
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await Db.LockAllAsync<Register>(ct);
        if (_scope.Actor.CompanyId is null || await Db.Register.AnyAsync(ct))
        {
            return;
        }

        var language = BizLanguages.Normalize((await _scope.CompanyAsync(ct)).Language);
        Db.Add(new Register { AppId = Guid.CreateVersion7(), Name = Text.In(language, "pos.Register.First"), Code = "1" });
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Which of <paramref name="items"/> are used goods.</summary>
    internal async Task<HashSet<Guid>> UsedAsync(IReadOnlyCollection<Guid> items, CancellationToken ct)
    {
        var reader = _scope.Service<IUsedItemReader>();
        return reader.Available && items.Count > 0 ? [.. (await reader.FindManyAsync(items, ct)).Select(u => u.ItemAppId)] : [];
    }

    internal static BizException NotFound() => new("not_found", "pos.Error.RegisterNotFound");

    /// <summary>The gross price of one piece for a customer nobody knows; an item without a price is missing.</summary>
    private async Task<Dictionary<Guid, decimal>> PricesAsync(IEnumerable<Guid> items, CancellationToken ct)
    {
        var today = await _scope.TodayAsync(ct);
        var prices = new Dictionary<Guid, decimal>();
        foreach (var item in items)
        {
            if (await _scope.Service<IItemReader>().LineAsync(new ItemLineRequest(item, 1m, null, today, PriceMode.Gross), ct) is { UnitPrice: { } price })
            {
                prices[item] = price;
            }
        }

        return prices;
    }

    private IQueryable<QuickKey> Keys(long register) => Db.QuickKey.Where(k => k.RegisterId == register || k.RegisterId == null);

    /// <summary>The till is there for whoever sells, looks at its shifts or sets it up.</summary>
    private void DemandAny()
    {
        if (!_scope.May(PosRights.Sell) && !_scope.May(PosRights.Manage))
        {
            _scope.Demand(PosRights.Read);
        }
    }

    private async Task<PosRegisterDto?> FindSavedAsync(Guid id, CancellationToken ct) => (await LoadAsync(Db.Register.Where(r => r.AppId == id), ct)).FirstOrDefault();

    private async Task<List<PosRegisterDto>> LoadAsync(IQueryable<Register> registers, CancellationToken ct)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return [];
        }

        var rows = await registers.AsNoTracking()
            .Select(r => new { Row = r, Shift = Db.Shift.Where(s => s.RegisterId == r.Id && s.State == TillShiftState.Open).Select(s => (Guid?)s.AppId).FirstOrDefault() })
            .ToListAsync(ct);
        var names = rows.Exists(r => r.Row.LocationAppId is not null) ? await _scope.LocationsAsync(ct) : new Dictionary<Guid, string>();
        return
        [
            .. rows.Select(r => new PosRegisterDto
            {
                Id = r.Row.AppId,
                Revision = r.Row.Revision,
                Name = r.Row.Name,
                Code = r.Row.Code,
                LocationId = r.Row.LocationAppId,
                LocationName = r.Row.LocationAppId is { } location ? names.GetValueOrDefault(location) : null,
                IsActive = r.Row.IsActive,
                OpenShiftId = r.Shift,
                LastCounted = r.Row.LastCounted,
            }),
        ];
    }
}
