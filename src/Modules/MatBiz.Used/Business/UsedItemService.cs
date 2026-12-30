using System.Runtime.CompilerServices;
using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Used;
using MatBiz.Domain;
using MatBiz.Domain.Tax;
using MatBiz.Used.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Used.Business;

/// <summary>
/// What is known of the items of the actor's company as used goods: condition, serial number, whether there is only this one, whether it is sold under the margin
/// scheme, and what it cost. What it cost shows only with <see cref="UsedRights.Margin"/>.
/// </summary>
public sealed class UsedItemService
{
    /// <summary>The largest purchase price.</summary>
    public const decimal MaxPrice = 10_000_000m;

    private readonly UsedScope _scope;
    private readonly MarginBook _book;

    internal UsedItemService(UsedScope scope, MarginBook book)
    {
        _scope = scope;
        _book = book;
    }

    /// <summary>Whether the actor may change what is known of a piece.</summary>
    public bool CanWrite => _scope.Actor.Has(UsedRights.Write);

    /// <summary>Whether the actor sees what the pieces cost.</summary>
    public bool SeesPurchase => _scope.SeesMargin;

    /// <summary>The currency of the company: every purchase price is in it.</summary>
    public Task<string> CurrencyAsync(CancellationToken ct = default) => _scope.CurrencyAsync(ct);

    /// <summary>What is known of an item (revision 0 when nobody described it); null when it does not exist or is a service.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<UsedItemDto?> GetAsync(Guid itemId, CancellationToken ct = default)
    {
        _scope.Demand(UsedRights.Read);
        if (await _scope.Items.FindAsync(itemId, ct) is not { Kind: ItemKind.Goods } item)
        {
            return null;
        }

        var row = await _scope.Db.UsedItem.AsNoTracking().SingleOrDefaultAsync(i => i.AppId == itemId, ct);
        return Dto(row ?? new UsedItem { AppId = itemId }, item, await _scope.ConditionsAsync(ct));
    }

    /// <summary>
    /// Writes what a person says of an item; it replaces everything that was known, but a purchase price or its day that is left out stays. Without <see cref="UsedRights.Margin"/> a purchase price is refused and the known one
    /// stays. A price a voucher gave, or with which the piece was sold, is not changed here.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>used_goods_only</c>, <c>used_unknown_condition</c>,
    /// <c>used_margin_unknown</c>, <c>used_piece_sold</c>, <c>used_other_price</c>, <c>used_price_locked</c>, <c>invalid_price</c>, <c>too_long</c>, <c>conflict</c>.</exception>
    public async Task<UsedItemDto> SaveAsync(Guid itemId, UsedItemInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var clean = await CheckAsync(itemId, input, ct);
        await _book.InTransactionAsync(
            async db =>
            {
                var row = await db.UsedItem.SingleOrDefaultAsync(i => i.AppId == itemId, ct);
                if (row is null)
                {
                    if (input.Revision is > 0)
                    {
                        throw new BizConflictException(0);
                    }

                    row = new UsedItem { AppId = itemId };
                    db.Add(row);
                }
                else
                {
                    db.ExpectRevision(row, input.Revision);
                }

                StaysUnique(row, clean);
                if (_scope.SeesMargin)
                {
                    SetPrice(row, clean);
                }

                await HasOnePriceAsync(db, row, clean, ct);
                row.UniqueSince = !clean.IsUnique ? null : row.IsUnique ? row.UniqueSince : _scope.Host.Clock.GetUtcNow().UtcDateTime;
                (row.Condition, row.ConditionNote, row.SerialNumber, row.IsUnique, row.MarginScheme) = (clean.Condition, clean.ConditionNote, clean.SerialNumber, clean.IsUnique, clean.MarginScheme);
                await MarginBook.FollowAsync(db, row, ct);
            },
            ct);
        if (clean.PurchasePrice is not null)
        {
            await _book.FillAsync(itemId, ct);
        }

        return await GetStoredAsync(itemId, ct);
    }

    /// <summary>Checks <paramref name="input"/> without saving it (the test run of an import).</summary>
    /// <exception cref="BizException">As <see cref="SaveAsync"/>.</exception>
    public async Task ValidateAsync(Guid itemId, UsedItemInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var clean = await CheckAsync(itemId, input, ct);
        if (await _scope.Db.UsedItem.AsNoTracking().SingleOrDefaultAsync(i => i.AppId == itemId, ct) is not { } row)
        {
            return;
        }

        StaysUnique(row, clean);
        if (_scope.SeesMargin)
        {
            SetPrice(row, clean);
        }

        await HasOnePriceAsync(_scope.Db, row, clean, ct);
    }

    /// <summary>What the list of the pieces offers (K-12).</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) =>
        UsedItemList.Definition(_scope.Actor.Language, await _scope.Lookups.ValuesAsync(UsedNames.ConditionLookup, includeInactive: true, ct), _scope.SeesMargin);

    /// <summary>A page of the pieces somebody described.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<UsedItemDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return UsedItemList.Page(await AllAsync(ct), request, _scope.SeesMargin);
    }

    /// <summary>Every piece the request selects, for the export (K-21).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async IAsyncEnumerable<UsedItemDto> ExportAsync(ListRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        foreach (var row in UsedItemList.Rows(await AllAsync(ct), request, _scope.SeesMargin))
        {
            yield return row;
        }
    }

    /// <summary>The pieces with these ids for <c>GET changes</c> (K-16).</summary>
    internal async Task<IReadOnlyList<UsedItemDto>> ManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct) => [.. (await AllAsync(ct, ids))];

    /// <summary>A single piece that is sold cannot become several of a kind.</summary>
    private static void StaysUnique(UsedItem row, UsedItemInput clean)
    {
        if (row.Status == UsedItemStatus.Sold && !clean.IsUnique)
        {
            throw UsedError.Of(UsedError.PieceSold, "used.Error.SoldStaysUnique", nameof(UsedItemInput.IsUnique));
        }
    }

    /// <summary>
    /// Several of a kind under the margin scheme have one purchase price (<see cref="VoucherHandler.IsOtherPrice"/>): an item whose vouchers brought different ones does not become such an item,
    /// also when somebody describes it only after the purchases.
    /// </summary>
    private static async Task HasOnePriceAsync(Data.UsedDbContext db, UsedItem row, UsedItemInput clean, CancellationToken ct)
    {
        if (clean is not { MarginScheme: true, IsUnique: false } || row is { MarginScheme: true, IsUnique: false })
        {
            return;
        }

        var (fits, price) = await VoucherHandler.OnePriceAsync(db, row.AppId, row.PurchasePrice, ct);
        row.PurchasePrice = fits ? price : throw UsedError.Of(UsedError.OtherPrice, "used.Error.OtherPrices", nameof(UsedItemInput.MarginScheme));
    }

    private static void SetPrice(UsedItem row, UsedItemInput clean)
    {
        // a client that leaves one out says nothing about it
        var (price, date) = (clean.SaysPurchasePrice ? clean.PurchasePrice : row.PurchasePrice, clean.SaysPurchaseDate ? clean.PurchaseDate : row.PurchaseDate);
        if (row.PurchasePrice == price && row.PurchaseDate == date)
        {
            return;
        }

        if (LockOf(row) is { } locked)
        {
            // empty fields do not ask for another price
            if (clean is { PurchasePrice: null, PurchaseDate: null })
            {
                return;
            }

            throw UsedError.Of("used_price_locked", "used.Error.PriceLocked." + locked, nameof(UsedItemInput.PurchasePrice));
        }

        (row.PurchasePrice, row.PurchaseDate) = (price, date);
    }

    /// <summary>Why the purchase price cannot be changed; a price that is missing can always be added.</summary>
    private static string? LockOf(UsedItem row) =>
        row.VoucherAppId is not null ? "voucher" : row is { Status: UsedItemStatus.Sold, PurchasePrice: not null } ? "sold" : null;

    private async Task<UsedItemInput> CheckAsync(Guid itemId, UsedItemInput input, CancellationToken ct)
    {
        _scope.Demand(UsedRights.Write);
        if (input.PurchasePrice is not null || input.PurchaseDate is not null)
        {
            _scope.Demand(UsedRights.Margin);
        }

        var item = await _scope.Items.FindAsync(itemId, ct) ?? throw new BizException("not_found", "used.Error.ItemNotFound");
        if (item.Kind != ItemKind.Goods)
        {
            throw UsedError.Of("used_goods_only", "used.Error.GoodsOnly", nameof(UsedItemInput.MarginScheme));
        }

        var condition = UsedError.Clean(input.Condition, UsedItem.KeyLength, nameof(UsedItemInput.Condition));
        if (condition is not null)
        {
            // a value that is switched off is no longer offered, but a piece that has it keeps it
            var known = await _scope.Lookups.ValuesAsync(UsedNames.ConditionLookup, includeInactive: true, ct);
            var value = known.FirstOrDefault(v => v.Key == condition);
            if (value is null || (!value.Active && !await _scope.Db.UsedItem.AnyAsync(i => i.AppId == itemId && i.Condition == condition, ct)))
            {
                throw UsedError.Of("used_unknown_condition", "used.Error.UnknownCondition", nameof(UsedItemInput.Condition), condition);
            }
        }

        if (input.MarginScheme && (await _scope.Taxes.ForCompanyAsync(ct)).Case(TaxCaseKeys.Margin) is null)
        {
            throw UsedError.Of("used_margin_unknown", "used.Error.MarginUnknown", nameof(UsedItemInput.MarginScheme));
        }

        if (input.PurchasePrice is < 0m or > MaxPrice)
        {
            throw UsedError.Of("invalid_price", "used.Error.Price", nameof(UsedItemInput.PurchasePrice));
        }

        var clean = input with
        {
            Condition = condition,
            ConditionNote = UsedError.Clean(input.ConditionNote, UsedItem.NoteLength, nameof(UsedItemInput.ConditionNote)),
            SerialNumber = UsedError.Clean(input.SerialNumber, UsedItem.SerialLength, nameof(UsedItemInput.SerialNumber)),
        };
        return input.PurchasePrice is { } price ? clean with { PurchasePrice = Rounding.Commercial(price, 4) } : clean;
    }

    /// <summary>The piece as saved, for the answer: whoever may write need not have the right to read.</summary>
    private async Task<UsedItemDto> GetStoredAsync(Guid itemId, CancellationToken ct) => Dto(
        await _scope.Db.UsedItem.AsNoTracking().SingleAsync(i => i.AppId == itemId, ct),
        await _scope.Items.FindAsync(itemId, ct) ?? throw new BizException("not_found", "used.Error.ItemNotFound"),
        await _scope.ConditionsAsync(ct));

    private async Task<List<UsedItemDto>> AllAsync(CancellationToken ct, IReadOnlyList<Guid>? ids = null)
    {
        _scope.Demand(UsedRights.Read);
        var rows = await _scope.Db.UsedItem.AsNoTracking().Where(i => ids == null || ids.Contains(i.AppId)).ToListAsync(ct);
        var items = (await _scope.Items.FindManyAsync([.. rows.Select(r => r.AppId)], ct)).ToDictionary(i => i.AppId);
        var names = await _scope.ConditionsAsync(ct);
        return [.. rows.Where(r => items.ContainsKey(r.AppId)).Select(r => Dto(r, items[r.AppId], names))];
    }

    private UsedItemDto Dto(UsedItem row, ItemRef item, IReadOnlyDictionary<string, string> conditions)
    {
        var dto = new UsedItemDto
        {
            Id = row.AppId,
            Revision = row.Revision,
            ItemNumber = item.Number,
            ItemName = item.Name,
            Condition = row.Condition,
            ConditionName = row.Condition is null ? null : conditions.GetValueOrDefault(row.Condition, row.Condition),
            ConditionNote = row.ConditionNote,
            SerialNumber = row.SerialNumber,
            IsUnique = row.IsUnique,
            MarginScheme = row.MarginScheme,
            Status = row.Status,
            SoldDocumentId = _scope.Actor.Has(UsedScope.ReadInvoices) ? row.SoldDocumentAppId : null,
        };
        return !_scope.SeesMargin ? dto : dto with
        {
            SeesPurchase = true,
            PurchasePrice = row.PurchasePrice,
            PurchaseDate = row.PurchaseDate,
            VoucherId = row.VoucherAppId,
            VoucherNumber = row.VoucherNumber,
            PurchaseLocked = LockOf(row),
            ProposedPurchasePrice = row.PurchasePrice is null ? item.PurchasePrice : null,
        };
    }
}
