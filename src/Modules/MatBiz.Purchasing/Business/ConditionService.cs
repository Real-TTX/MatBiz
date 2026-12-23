using System.Runtime.CompilerServices;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Lists;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// What items cost at the suppliers of the actor's company, and what it knows of a supplier (W-03). A supplier has at most one condition for an item;
/// of the conditions of an item exactly one is the preferred one: the first, until somebody prefers another.
/// </summary>
public sealed class ConditionService
{
    /// <summary>The most days goods take.</summary>
    public const int MaxLeadTimeDays = 365;

    /// <summary>The most days to pay.</summary>
    public const int MaxPaymentTermDays = 3650;

    /// <summary>The largest price.</summary>
    public const decimal MaxPrice = 10_000_000m;

    private readonly PurchasingContext _context;

    internal ConditionService(PurchasingContext context)
    {
        _context = context;
    }

    /// <summary>Whether the actor may change conditions and what is known of a supplier.</summary>
    public bool CanManage => _context.Actor.Has(PurchasingModule.Conditions);

    /// <summary>What the list of the conditions offers (K-12).</summary>
    public Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) =>
        Task.FromResult(ConditionList.Spec.Describe(_context.Actor.Language));

    /// <summary>A page of the conditions, by item.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<SupplierConditionDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _context.Demand(PurchasingModule.Read);
        return ConditionList.Page(await AllAsync(null, null, ct), request);
    }

    /// <summary>Every condition the request selects, for the export (K-21).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async IAsyncEnumerable<SupplierConditionDto> ExportAsync(ListRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _context.Demand(PurchasingModule.Export);
        _context.Demand(PurchasingModule.Read);
        foreach (var row in ConditionList.Rows(await AllAsync(null, null, ct), request))
        {
            yield return row;
        }
    }

    /// <summary>Where an item can be bought, the preferred supplier first, then by price.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<SupplierConditionDto>> SourcesAsync(Guid itemId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingModule.Read);
        return Sorted(await AllAsync([itemId], null, ct));
    }

    /// <summary>What can be bought at a supplier, by item.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<SupplierConditionDto>> OfSupplierAsync(Guid supplierId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingModule.Read);
        return [.. (await AllAsync(null, supplierId, ct)).OrderBy(c => c.ItemName, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.ItemNumber, StringComparer.Ordinal)];
    }

    /// <summary>One condition; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<SupplierConditionDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        _context.Demand(PurchasingModule.Read);
        return await FindAsync(id, ct);
    }

    /// <summary>
    /// Creates (<see cref="SupplierConditionInput.Id"/> null, or with <paramref name="create"/> the id the client chose) or changes a condition. The first one of
    /// an item is the preferred one; preferring another takes it from the one before. Supplier and item of a stored one stay.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>unknown_supplier</c>, <c>unknown_item</c>, <c>invalid_price</c>,
    /// <c>invalid_currency</c>, <c>invalid_quantity</c>, <c>invalid_days</c>, <c>too_long</c>, <c>condition_exists</c>, <c>condition_fixed</c>, <c>not_found</c>,
    /// <c>conflict</c>.</exception>
    public async Task<SupplierConditionDto> SaveAsync(SupplierConditionInput input, bool create = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(PurchasingModule.Conditions);
        var sku = PurchasingError.Clean(input.SupplierSku, SupplierCondition.SkuLength, nameof(SupplierConditionInput.SupplierSku));
        var price = input.Price is { } given ? Rounding.Commercial(given, 4) : throw PurchasingError.Of("required", "purchasing.Error.PriceRequired", nameof(SupplierConditionInput.Price));
        if (price is < 0m or > MaxPrice)
        {
            throw PurchasingError.Of("invalid_price", "purchasing.Error.Price", nameof(SupplierConditionInput.Price));
        }

        var least = StockRules.Round(input.MinQuantity ?? 1m);
        if (least is <= 0m or > StockRules.MaxQuantity)
        {
            throw PurchasingError.Of("invalid_quantity", "purchasing.Error.MinQuantity", nameof(SupplierConditionInput.MinQuantity));
        }

        var days = input.LeadTimeDays ?? 0;
        if (days is < 0 or > MaxLeadTimeDays)
        {
            throw PurchasingError.Of("invalid_days", "purchasing.Error.LeadTime", nameof(SupplierConditionInput.LeadTimeDays), MaxLeadTimeDays);
        }

        var currency = string.IsNullOrWhiteSpace(input.Currency) ? await _context.CurrencyAsync(ct) : input.Currency.Trim().ToUpperInvariant();
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
        {
            throw PurchasingError.Of("invalid_currency", "purchasing.Error.Currency", nameof(SupplierConditionInput.Currency));
        }

        var isNew = input.Id is null || create;
        if (isNew)
        {
            await RequireAsync(input.SupplierId, input.ItemId, ct);
        }

        var db = _context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // two saves at once: the second one sees what the first one made, so an item always has one preferred supplier
        await db.LockAllAsync<SupplierCondition>(ct);
        SupplierCondition condition;
        if (isNew)
        {
            if (await db.SupplierCondition.AnyAsync(c => c.SupplierId == input.SupplierId && c.ItemId == input.ItemId, ct))
            {
                throw PurchasingError.Of("condition_exists", "purchasing.Error.ConditionExists", nameof(SupplierConditionInput.SupplierId));
            }

            condition = new SupplierCondition
            {
                AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(), SupplierId = input.SupplierId, ItemId = input.ItemId,
            };
        }
        else
        {
            condition = await db.SupplierCondition.FirstOrDefaultAsync(c => c.AppId == input.Id, ct) ?? throw new BizException("not_found", "purchasing.Error.ConditionNotFound");
            db.ExpectRevision(condition, input.Revision);
            if ((input.SupplierId != Guid.Empty && input.SupplierId != condition.SupplierId) || (input.ItemId != Guid.Empty && input.ItemId != condition.ItemId))
            {
                throw PurchasingError.Of("condition_fixed", "purchasing.Error.ConditionFixed", null);
            }
        }

        var before = await db.SupplierCondition.FirstOrDefaultAsync(c => c.ItemId == condition.ItemId && c.IsPreferred && c.AppId != condition.AppId, ct);
        var preferred = input.IsPreferred == true || condition.IsPreferred || before is null;
        if (preferred && before is not null)
        {
            // first the old one: the index allows one preferred supplier at a time
            before.IsPreferred = false;
            Publish(before);
            await db.SaveChangesAsync(ct);
        }

        (condition.SupplierSku, condition.Price, condition.Currency, condition.MinQuantity, condition.LeadTimeDays, condition.IsPreferred) = (sku, price, currency, least, days, preferred);
        if (condition.Id == 0)
        {
            db.SupplierCondition.Add(condition);
        }

        if (db.ChangeTracker.HasChanges())
        {
            Publish(condition);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await FindAsync(condition.AppId, ct))!;
    }

    /// <summary>Deletes a condition. Was it the preferred one, the cheapest of the others takes its place.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _context.Demand(PurchasingModule.Conditions);
        var db = _context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<SupplierCondition>(ct);
        var condition = await db.SupplierCondition.FirstOrDefaultAsync(c => c.AppId == id, ct) ?? throw new BizException("not_found", "purchasing.Error.ConditionNotFound");
        db.ExpectRevision(condition, revision);
        await RemoveAsync([condition], ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Forgets a supplier or an item that is gone: its conditions, and what was known of the supplier. As the system of the company.</summary>
    internal async Task ForgetAsync(Guid? supplierId, Guid? itemId, CancellationToken ct)
    {
        var db = _context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<SupplierCondition>(ct);
        await RemoveAsync(await db.SupplierCondition.Where(c => c.SupplierId == supplierId || c.ItemId == itemId).ToListAsync(ct), ct);
        if (supplierId is not null)
        {
            db.SupplierProfile.RemoveRange(await db.SupplierProfile.Where(p => p.SupplierId == supplierId).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    /// <summary>What the company knows of a supplier; an empty one (revision 0) while nothing was saved.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<SupplierProfileDto> ProfileAsync(Guid supplierId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingModule.Read);
        return await StoredProfileAsync(supplierId, ct) ?? new SupplierProfileDto { SupplierId = supplierId };
    }

    /// <summary>Saves what the company knows of a supplier.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>unknown_supplier</c>, <c>invalid_days</c>, <c>required</c>: no reason for a block;
    /// <c>too_long</c>, <c>conflict</c>.</exception>
    public async Task<SupplierProfileDto> SaveProfileAsync(Guid supplierId, SupplierProfileInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(PurchasingModule.Conditions);
        var account = PurchasingError.Clean(input.CustomerAccount, SupplierProfile.AccountLength, nameof(SupplierProfileInput.CustomerAccount));
        if (input.PaymentTermDays is < 0 or > MaxPaymentTermDays)
        {
            throw PurchasingError.Of("invalid_days", "purchasing.Error.PaymentTerm", nameof(SupplierProfileInput.PaymentTermDays), MaxPaymentTermDays);
        }

        var reason = input.IsBlocked ? PurchasingError.Clean(input.BlockReason, SupplierProfile.ReasonLength, nameof(SupplierProfileInput.BlockReason)) : null;
        if (input.IsBlocked && reason is null)
        {
            throw PurchasingError.Of("required", "purchasing.Error.BlockReason", nameof(SupplierProfileInput.BlockReason));
        }

        if (await _context.Contacts.FindAsync(supplierId, ct) is null)
        {
            throw PurchasingError.Of("unknown_supplier", "purchasing.Error.SupplierUnknown", null);
        }

        var db = _context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<SupplierProfile>(ct);
        var profile = await db.SupplierProfile.FirstOrDefaultAsync(p => p.SupplierId == supplierId, ct);
        if (profile is null)
        {
            profile = new SupplierProfile { SupplierId = supplierId };
            db.SupplierProfile.Add(profile);
        }
        else
        {
            db.ExpectRevision(profile, input.Revision);
        }

        (profile.CustomerAccount, profile.PaymentTermDays, profile.IsBlocked, profile.BlockReason) = (account, input.PaymentTermDays, input.IsBlocked, reason);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await StoredProfileAsync(supplierId, ct))!;
    }

    /// <summary>What was saved of a supplier, for whoever may know it already; null for nothing.</summary>
    internal Task<SupplierProfileDto?> StoredProfileAsync(Guid supplierId, CancellationToken ct) =>
        _context.Db.SupplierProfile.AsNoTracking().Where(p => p.SupplierId == supplierId)
            .Select(p => new SupplierProfileDto
            {
                SupplierId = p.SupplierId,
                CustomerAccount = p.CustomerAccount,
                PaymentTermDays = p.PaymentTermDays,
                IsBlocked = p.IsBlocked,
                BlockReason = p.BlockReason,
                Revision = p.Revision,
            })
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// The conditions with the names of supplier and item, for whoever may read them already; without those whose supplier or item is gone. The names come
    /// from two other modules, so the list is worked out in memory (as the stocks of W-01).
    /// </summary>
    internal async Task<IReadOnlyList<SupplierConditionDto>> AllAsync(IReadOnlyCollection<Guid>? items, Guid? supplierId, CancellationToken ct, IReadOnlyCollection<Guid>? ids = null) =>
        [.. (await RowsAsync(items, supplierId, ct, ids)).Select(r => r.Condition)];

    /// <summary>The same with what the reorder proposal has to know: whether the contact is still an active supplier.</summary>
    internal async Task<IReadOnlyList<ConditionRow>> RowsAsync(IReadOnlyCollection<Guid>? items, Guid? supplierId, CancellationToken ct, IReadOnlyCollection<Guid>? ids = null)
    {
        var query = _context.Db.SupplierCondition.AsNoTracking();
        if (items is not null)
        {
            query = query.Where(c => items.Contains(c.ItemId));
        }

        if (supplierId is not null)
        {
            query = query.Where(c => c.SupplierId == supplierId);
        }

        if (ids is not null)
        {
            query = query.Where(c => ids.Contains(c.AppId));
        }

        var found = await query.OrderBy(c => c.Id).ToListAsync(ct);
        if (found.Count == 0)
        {
            return [];
        }

        var suppliers = (await _context.Contacts.FindManyAsync([.. found.Select(c => c.SupplierId).Distinct()], ct)).ToDictionary(c => c.AppId);
        var known = (await _context.Items.FindManyAsync([.. found.Select(c => c.ItemId).Distinct()], ct)).ToDictionary(i => i.AppId);
        var blocked = (await _context.Db.SupplierProfile.AsNoTracking().Where(p => p.IsBlocked).Select(p => p.SupplierId).ToListAsync(ct)).ToHashSet();
        return
        [
            .. found.Where(c => suppliers.ContainsKey(c.SupplierId) && known.ContainsKey(c.ItemId)).Select(c => new ConditionRow(
                new SupplierConditionDto
                {
                    Id = c.AppId,
                    SupplierId = c.SupplierId,
                    SupplierNumber = suppliers[c.SupplierId].Number,
                    SupplierName = suppliers[c.SupplierId].Name,
                    ItemId = c.ItemId,
                    ItemNumber = known[c.ItemId].Number,
                    ItemName = known[c.ItemId].Name,
                    Unit = known[c.ItemId].UnitLabel,
                    SupplierSku = c.SupplierSku,
                    Price = c.Price,
                    Currency = c.Currency,
                    MinQuantity = c.MinQuantity,
                    LeadTimeDays = c.LeadTimeDays,
                    IsPreferred = c.IsPreferred,
                    SupplierBlocked = blocked.Contains(c.SupplierId),
                    Revision = c.Revision,
                    Updated = c.UpdateDate,
                },
                suppliers[c.SupplierId] is { IsSupplier: true, Status: ContactStatus.Active })),
        ];
    }

    /// <summary>A condition, and whether its contact is still an active supplier (<see cref="SupplierConditionDto.SupplierBlocked"/> is the block of the profile).</summary>
    internal sealed record ConditionRow(SupplierConditionDto Condition, bool SupplierUsable);

    internal static IReadOnlyList<SupplierConditionDto> Sorted(IEnumerable<SupplierConditionDto> conditions) =>
        [.. conditions.OrderByDescending(c => c.IsPreferred).ThenBy(c => c.Price).ThenBy(c => c.SupplierName, StringComparer.CurrentCultureIgnoreCase)];

    private async Task<SupplierConditionDto?> FindAsync(Guid id, CancellationToken ct) => (await AllAsync(null, null, ct, [id])).FirstOrDefault();

    /// <summary>Removes conditions inside the transaction of the caller, who holds the lock; an item that loses its preferred supplier gets the next one.</summary>
    private async Task RemoveAsync(IReadOnlyList<SupplierCondition> gone, CancellationToken ct)
    {
        var db = _context.Db;
        foreach (var condition in gone)
        {
            Publish(condition, deleted: true);
        }

        db.SupplierCondition.RemoveRange(gone);
        await db.SaveChangesAsync(ct);
        var currency = await _context.CurrencyAsync(ct);
        foreach (var item in gone.Where(c => c.IsPreferred).Select(c => c.ItemId).Distinct())
        {
            // prices in two currencies cannot be compared: the one of the company comes first
            var next = (await db.SupplierCondition.Where(c => c.ItemId == item).ToListAsync(ct))
                .OrderByDescending(c => c.Currency == currency).ThenBy(c => c.Price).ThenBy(c => c.LeadTimeDays).ThenBy(c => c.Id).FirstOrDefault();
            if (next is not null)
            {
                next.IsPreferred = true;
                Publish(next);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task RequireAsync(Guid supplierId, Guid itemId, CancellationToken ct)
    {
        if (supplierId == Guid.Empty)
        {
            throw PurchasingError.Of("required", "purchasing.Error.SupplierRequired", nameof(SupplierConditionInput.SupplierId));
        }

        if (itemId == Guid.Empty)
        {
            throw PurchasingError.Of("required", "purchasing.Error.ItemRequired", nameof(SupplierConditionInput.ItemId));
        }

        if (await _context.Contacts.FindAsync(supplierId, ct) is not { IsSupplier: true, Status: ContactStatus.Active })
        {
            throw PurchasingError.Of("unknown_supplier", "purchasing.Error.SupplierUnknown", nameof(SupplierConditionInput.SupplierId));
        }

        if (await _context.Items.FindAsync(itemId, ct) is null)
        {
            throw PurchasingError.Of("unknown_item", "purchasing.Error.ItemUnknown", nameof(SupplierConditionInput.ItemId));
        }
    }

    private void Publish(SupplierCondition condition, bool deleted = false) => _context.Db.Publish(PurchasingEvents.ConditionChanged, 1, new ConditionChangedEvent
    {
        ConditionId = condition.AppId,
        SupplierId = condition.SupplierId,
        ItemId = condition.ItemId,
        SupplierSku = condition.SupplierSku,
        Price = condition.Price,
        Currency = condition.Currency,
        MinQuantity = condition.MinQuantity,
        LeadTimeDays = condition.LeadTimeDays,
        IsPreferred = condition.IsPreferred,
        Deleted = deleted,
    });
}

/// <summary>What the list of the conditions offers (K-12). Its rows come from three modules, so they are searched, filtered and sorted in memory.</summary>
internal static class ConditionList
{
    /// <summary>The id of the list and of its export.</summary>
    public const string Id = "purchasing.conditions";

    /// <summary>The filter by what is up with a condition.</summary>
    public const string ShowFilter = "show";

    public const string ShowPreferred = "preferred";

    public const string ShowBlocked = "blocked";

    public static ListSpec<SupplierConditionDto> Spec { get; } = new()
    {
        Id = Id,
        Title = "purchasing.Conditions.Title",
        Search = (query, _) => query,
        Filters =
        [
            new FilterSpec<SupplierConditionDto>(
                ShowFilter,
                "purchasing.Filter.Show",
                [new FilterOptionDto(ShowPreferred, "purchasing.Filter.Preferred"), new FilterOptionDto(ShowBlocked, "purchasing.Filter.Blocked")],
                (query, value) => value == ShowPreferred ? query.Where(c => c.IsPreferred) : query.Where(c => c.SupplierBlocked)),
        ],
        Sorts =
        [
            SortSpec<SupplierConditionDto>.By("item", "purchasing.Column.Item", c => c.ItemName),
            SortSpec<SupplierConditionDto>.By("supplier", "purchasing.Column.Supplier", c => c.SupplierName),
            SortSpec<SupplierConditionDto>.By("price", "purchasing.Column.Price", c => c.Price),
        ],
        DefaultSort = "item",
        Columns =
        [
            new ColumnSpec("item", "purchasing.Column.Item", Fixed: true),
            new ColumnSpec("supplier", "purchasing.Column.Supplier"),
            new ColumnSpec("sku", "purchasing.Column.SupplierSku"),
            new ColumnSpec("price", "purchasing.Column.Price", Numeric: true),
            new ColumnSpec("min", "purchasing.Column.MinQuantity", Numeric: true),
            new ColumnSpec("leadTime", "purchasing.Column.LeadTime", Numeric: true),
        ],
    };

    public static PageResult<SupplierConditionDto> Page(IReadOnlyList<SupplierConditionDto> all, ListRequest request)
    {
        var found = Rows(all, request);
        var size = Math.Clamp(request.PageSize ?? Spec.PageSize, 1, ListRequest.MaxPageSize);
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (found.Count + size - 1) / size));
        return new PageResult<SupplierConditionDto>([.. found.Skip((page - 1) * size).Take(size)], all.Count, found.Count, page, size);
    }

    /// <summary>The rows the search and the filters let through, sorted; every word of the search is in a name, a number or the supplier's number.</summary>
    public static IReadOnlyList<SupplierConditionDto> Rows(IReadOnlyList<SupplierConditionDto> all, ListRequest request)
    {
        var words = (request.Search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var query = all.Where(c => words.All(w => new[] { c.ItemName, c.ItemNumber, c.SupplierName, c.SupplierNumber, c.SupplierSku }.Any(t => t?.Contains(w, StringComparison.CurrentCultureIgnoreCase) == true)))
            .AsQueryable();
        foreach (var filter in Spec.Filters)
        {
            if (request.Filters.TryGetValue(filter.Name, out var value) && filter.Offers(value))
            {
                query = filter.Apply(query, value);
            }
        }

        var sort = Spec.Sorts.FirstOrDefault(s => s.Name == request.Sort) ?? Spec.Sorts.First(s => s.Name == Spec.DefaultSort);
        return [.. sort.Order(query, request.Descending ?? false).ThenByDescending(c => c.IsPreferred)];
    }
}

/// <summary>The conditions for <c>GET changes</c> (K-16): the DTO of <c>GET purchasing/conditions</c>.</summary>
internal sealed class ConditionChangeRecords(ConditionService conditions) : Kernel.Client.IChangeRecords
{
    public string RecordType => PurchasingModule.ConditionType;

    public string? ReadPermission => PurchasingModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await conditions.AllAsync(null, null, ct, ids)).ToDictionary(c => c.Id, c => (object)c);
}

/// <summary>What is known of suppliers for <c>GET changes</c> (K-16): the DTO of <c>GET purchasing/suppliers/{id}</c>.</summary>
internal sealed class SupplierChangeRecords(PurchasingContext context, ConditionService conditions) : Kernel.Client.IChangeRecords
{
    public string RecordType => PurchasingModule.SupplierType;

    public string? ReadPermission => PurchasingModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var found = await context.Db.SupplierProfile.AsNoTracking().Where(p => ids.Contains(p.AppId)).Select(p => new { p.AppId, p.SupplierId }).ToListAsync(ct);
        var records = new Dictionary<Guid, object>();
        foreach (var profile in found)
        {
            if (await conditions.StoredProfileAsync(profile.SupplierId, ct) is { } dto)
            {
                records[profile.AppId] = dto;
            }
        }

        return records;
    }
}
