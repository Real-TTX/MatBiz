using System.Runtime.CompilerServices;
using MatBiz.Contracts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Used;
using MatBiz.Domain;
using MatBiz.Used.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Used.Business;

/// <summary>The margins of the used goods sold under the margin scheme: the entries and sums of a period, and the sales whose margin is not known yet.</summary>
public sealed class MarginService
{
    private static readonly MarginGapReason[] Closable = [MarginGapReason.PurchasePrice, MarginGapReason.Item];

    private readonly UsedScope _scope;
    private readonly MarginBook _book;

    internal MarginService(UsedScope scope, MarginBook book)
    {
        _scope = scope;
        _book = book;
    }

    /// <summary>The days a query means: without any the current month, without the last one the month of the first.</summary>
    public async Task<(DateOnly From, DateOnly To)> PeriodAsync(MarginQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var day = query.From ?? query.To ?? await _scope.TodayAsync(ct);
        var from = query.From ?? new DateOnly(day.Year, day.Month, 1);
        var to = query.To ?? new DateOnly(from.Year, from.Month, DateTime.DaysInMonth(from.Year, from.Month));
        return to >= from ? (from, to) : throw UsedError.Of("invalid_period", "used.Error.Period", nameof(MarginQuery.To));
    }

    /// <summary>The entries of a period, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>invalid_period</c>.</exception>
    public async Task<PageResult<MarginRecordDto>> ListAsync(MarginQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _scope.Demand(UsedRights.Margin);
        var (from, to) = await PeriodAsync(query, ct);
        var rows = Between(from, to, query.By);
        var count = await rows.CountAsync(ct);
        var size = Math.Clamp(query.PageSize, 1, 200);
        var page = Math.Clamp(query.Page, 1, Math.Max(1, (count + size - 1) / size));
        var found = await Ordered(rows, query.By).Reverse().Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PageResult<MarginRecordDto>([.. found.Select(Dto)], count, count, page, size);
    }

    /// <summary>The sums of a period per rate, and what is missing in it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>invalid_period</c>.</exception>
    public async Task<MarginTotals> TotalsAsync(MarginQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _scope.Demand(UsedRights.Margin);
        var (from, to) = await PeriodAsync(query, ct);
        return await SumAsync(from, to, query.By, ct);
    }

    /// <summary>Every entry of a period for the export, the oldest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>invalid_period</c>.</exception>
    public async IAsyncEnumerable<MarginRecordDto> ExportAsync(MarginQuery query, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _scope.Demand(UsedRights.Margin);
        var (from, to) = await PeriodAsync(query, ct);
        foreach (var row in await EntriesAsync(from, to, query.By, ct))
        {
            yield return row;
        }
    }

    /// <summary>A sale without a margin; null when there is none (any more).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<MarginGapDto?> GapAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(UsedRights.Margin);
        return await _scope.Db.MarginGap.AsNoTracking().SingleOrDefaultAsync(g => g.AppId == id, ct) is { } gap ? Dto(gap) : null;
    }

    /// <summary>
    /// Says what one piece of a sale without a margin cost: for a line without an item, and for a piece the company bought again since. The entries of the sale, its
    /// credit notes and cash discounts are written, each on its own day.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>required</c>, <c>invalid_price</c>, <c>used_gap_closed</c>.</exception>
    public async Task CloseGapAsync(Guid id, MarginGapInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(UsedRights.Margin, UsedRights.Write);
        var price = input.PurchasePrice ?? throw UsedError.Of("required", "used.Error.PriceRequired", nameof(MarginGapInput.PurchasePrice));
        if (price is < 0m or > UsedItemService.MaxPrice)
        {
            throw UsedError.Of("invalid_price", "used.Error.Price", nameof(MarginGapInput.PurchasePrice));
        }

        Guid? item = null;
        await _book.InTransactionAsync(
            async db =>
            {
                var gap = await db.MarginGap.SingleOrDefaultAsync(g => g.AppId == id, ct) ?? throw new BizException("not_found", "used.Error.GapNotFound");
                if (!CanClose(gap.Reason))
                {
                    throw UsedError.Of("used_gap_closed", "used.Error.GapCannotClose", null);
                }

                gap.PurchasePrice = Rounding.Commercial(price, 4);
                item = gap.ItemAppId;
            },
            ct);
        await _book.FillAsync(item, ct);
    }

    /// <summary>Whether a purchase price is all that is missing.</summary>
    public static bool CanClose(MarginGapReason reason) => Closable.Contains(reason);

    /// <summary>How many sales wait for a purchase price (<see cref="GapTodoSource"/>); what misses something else nobody can add.</summary>
    internal Task<int> GapsAsync(CancellationToken ct) => _scope.Db.MarginGap.CountAsync(g => Closable.Contains(g.Reason), ct);

    /// <summary>The first day of a sale that waits for a purchase price; null for none.</summary>
    internal Task<DateOnly?> FirstGapAsync(CancellationToken ct) => _scope.Db.MarginGap.Where(g => Closable.Contains(g.Reason)).MinAsync(g => (DateOnly?)g.SupplyDate, ct);

    internal async Task<MarginTotals> SumAsync(DateOnly from, DateOnly to, InvoiceDateKind by, CancellationToken ct)
    {
        var rates = await Between(from, to, by).GroupBy(r => r.RatePercent).Select(g => new MarginRateTotal(
            g.Key, g.Sum(r => r.SalePrice), g.Sum(r => r.PurchasePrice), g.Sum(r => r.Margin), g.Sum(r => r.MarginNet), g.Sum(r => r.MarginVat))).ToListAsync(ct);
        var gaps = _scope.Db.MarginGap.AsNoTracking();
        gaps = by == InvoiceDateKind.SupplyDate ? gaps.Where(g => g.SupplyDate >= from && g.SupplyDate <= to) : gaps.Where(g => g.DocumentDate >= from && g.DocumentDate <= to);
        var missing = await gaps.OrderBy(g => g.SupplyDate).ThenBy(g => g.Id).ToListAsync(ct);
        return new MarginTotals(from, to, by, await _scope.CurrencyAsync(ct), [.. rates.OrderByDescending(r => r.RatePercent)], [.. missing.Select(Dto)]);
    }

    internal async Task<IReadOnlyList<MarginRecordDto>> EntriesAsync(DateOnly from, DateOnly to, InvoiceDateKind by, CancellationToken ct) =>
        [.. (await Ordered(Between(from, to, by), by).ToListAsync(ct)).Select(Dto)];

    /// <summary>The entries of the days; one that changed no amount (a discount of an invoice that was taken back completely) is not shown.</summary>
    private IQueryable<MarginRecord> Between(DateOnly from, DateOnly to, InvoiceDateKind by)
    {
        var rows = _scope.Db.MarginRecord.AsNoTracking().Where(r => r.Kind == MarginRecordKind.Sale || r.SalePrice != 0m || r.PurchasePrice != 0m || r.Margin != 0m || r.MarginVat != 0m);
        return by == InvoiceDateKind.SupplyDate ? rows.Where(r => r.SupplyDate >= from && r.SupplyDate <= to) : rows.Where(r => r.DocumentDate >= from && r.DocumentDate <= to);
    }

    private static IOrderedQueryable<MarginRecord> Ordered(IQueryable<MarginRecord> rows, InvoiceDateKind by) =>
        (by == InvoiceDateKind.SupplyDate ? rows.OrderBy(r => r.SupplyDate) : rows.OrderBy(r => r.DocumentDate)).ThenBy(r => r.Id);

    private static MarginRecordDto Dto(MarginRecord r) => new()
    {
        Id = r.AppId,
        Kind = r.Kind,
        DocumentId = r.DocumentAppId,
        DocumentType = r.DocumentType,
        DocumentNumber = r.DocumentNumber,
        DocumentDate = r.DocumentDate,
        SupplyDate = r.SupplyDate,
        PaymentId = r.Kind == MarginRecordKind.CashDiscount ? r.SourceAppId : null,
        ItemAppId = r.ItemAppId,
        ItemNumber = r.ItemNumber,
        Name = r.Name,
        Quantity = r.Quantity,
        SalePrice = r.SalePrice,
        PurchasePrice = r.PurchasePrice,
        Margin = r.Margin,
        MarginNet = r.MarginNet,
        MarginVat = r.MarginVat,
        RatePercent = r.RatePercent,
    };

    private static MarginGapDto Dto(MarginGap g) =>
        new(g.AppId, g.DocumentAppId, g.DocumentNumber, g.DocumentDate, g.SupplyDate, g.ItemAppId, g.ItemNumber, g.Name, g.Quantity, g.SalePrice, g.Reason);
}

/// <summary><see cref="IMarginReader"/> while the module is on.</summary>
internal sealed class MarginReader(MarginService margins) : IMarginReader
{
    public bool Available => true;

    public Task<MarginTotals> TotalsAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.SupplyDate, CancellationToken ct = default) => margins.SumAsync(from, to, by, ct);

    public Task<IReadOnlyList<MarginRecordDto>> EntriesAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.SupplyDate, CancellationToken ct = default) =>
        margins.EntriesAsync(from, to, by, ct);
}

/// <summary><see cref="IUsedItemReader"/> while the module is on.</summary>
internal sealed class UsedItemReader(UsedScope scope) : IUsedItemReader
{
    public bool Available => true;

    public async Task<UsedItemInfo?> FindAsync(Guid itemAppId, CancellationToken ct = default) => (await FindManyAsync([itemAppId], ct)).SingleOrDefault();

    public async Task<IReadOnlyList<UsedItemInfo>> FindManyAsync(IReadOnlyCollection<Guid> itemAppIds, CancellationToken ct = default)
    {
        var rows = await scope.Db.UsedItem.AsNoTracking().Where(i => itemAppIds.Contains(i.AppId)).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var names = await scope.ConditionsAsync(ct);
        return
        [
            .. rows.Select(r => new UsedItemInfo(
                r.AppId, r.Condition, r.Condition is null ? null : names.GetValueOrDefault(r.Condition, r.Condition), r.ConditionNote, r.SerialNumber, r.IsUnique, r.MarginScheme, r.Status)),
        ];
    }
}
