using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Stock;
using MatBiz.Domain;
using MatBiz.Domain.Purchasing;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Purchasing.Models;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// What should be ordered (W-03): the items below their reorder level less what is on its way, each from its preferred or cheapest supplier. Nothing is
/// ordered by itself: a proposal becomes drafts, one for each supplier, and drafts count as ordered from then on. So the same proposal taken twice, by one
/// person or by two at once, orders nothing twice.
/// </summary>
public sealed class ReorderService
{
    /// <summary>The module stock is off: nobody knows what is missing.</summary>
    public const string StockOff = "stock_off";

    private readonly PurchasingContext _context;
    private readonly ConditionService _conditions;
    private readonly IPurchaseReader _reader;

    internal ReorderService(PurchasingContext context, ConditionService conditions, IPurchaseReader reader) => (_context, _conditions, _reader) = (context, conditions, reader);

    /// <summary>Whether there is a proposal at all: it needs the module stock.</summary>
    public bool Available => _context.Stock.Available;

    /// <summary>Whether the one who acts makes orders of it.</summary>
    public bool CanOrder => _context.Actor.Has(PurchasingModule.Write);

    /// <summary>What should be ordered now, those with a supplier first, by supplier and number.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>stock_off</c>.</exception>
    public async Task<ReorderProposalDto> ProposeAsync(CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.Read);
        var (lines, covered) = await LinesAsync(ct);
        return new ReorderProposalDto
        {
            Lines = lines,
            Covered = covered.Count,
            Totals = [.. lines.Where(l => l.Currency is not null).GroupBy(l => l.Currency!).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new ReorderTotalDto(g.Key, g.Sum(l => l.Amount ?? 0m)))],
            Suppliers = lines.Where(l => l.SupplierId is not null).Select(l => l.SupplierId).Distinct().Count(),
        };
    }

    /// <summary>
    /// Makes drafts of orders from the proposal as it is at this moment, one for each supplier and currency. Items that were ordered meanwhile, also as
    /// a draft, are left out and named.
    /// </summary>
    /// <param name="input">The items; null or none for every one that has a supplier.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>stock_off</c>.</exception>
    public async Task<ReorderResultDto> CreateOrdersAsync(ReorderOrdersInput? input = null, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.Read);
        _context.Demand(PurchasingModule.Write);
        var chosen = input?.Items is { Count: > 0 } items ? items.ToHashSet() : null;

        // one at a time in a company: the second one waits here and then sees the drafts the first one made
        var db = _context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<SupplierCondition>(ct);
        var (lines, _) = await LinesAsync(ct);
        var wanted = lines.Where(l => chosen?.Contains(l.ItemId) != false).ToList();
        var orders = new List<ReorderOrderDto>();
        foreach (var group in wanted.Where(l => l.SupplierId is not null).GroupBy(l => (Supplier: l.SupplierId!.Value, l.Currency)))
        {
            orders.Add(await DraftAsync(group.Key.Supplier, group.Key.Currency!, [.. group], ct));
        }

        await tx.CommitAsync(ct);
        return new ReorderResultDto
        {
            Orders = orders,
            Covered = chosen is null ? [] : [.. chosen.Except(lines.Select(l => l.ItemId)).Order()],
            WithoutSupplier = [.. wanted.Where(l => l.SupplierId is null).Select(l => l.ItemId)],
        };
    }

    private async Task<ReorderOrderDto> DraftAsync(Guid supplier, string currency, IReadOnlyList<ReorderLineDto> lines, CancellationToken ct)
    {
        var editor = _context.Editor;
        var input = await editor.ApplyContactAsync(PurchasingDocuments.Order, await editor.NewAsync(PurchasingDocuments.Order, _context.Defaults.Order, ct) with { Currency = currency }, supplier, ct: ct);
        input = input with { Currency = currency };
        var resolved = new List<DocumentLineInput>();
        foreach (var line in lines)
        {
            resolved.Add(await editor.ResolveLineAsync(PurchasingDocuments.Order, input, line.ItemId, line.Quantity, ct: ct));
        }

        var fields = new Dictionary<string, JsonElement>(input.Fields ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
        if (lines.Max(l => l.LeadTimeDays) is > 0 and var days)
        {
            fields[PurchasingDocuments.ExpectedDate] = JsonSerializer.SerializeToElement((await _context.TodayAsync(ct)).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        var order = await _context.Documents.CreateAsync(PurchasingDocuments.Order, input with { Lines = resolved, Fields = fields }, ct);
        return new ReorderOrderDto(order.Id, supplier, order.Contact?.Name, resolved.Count);
    }

    /// <summary>The items to order, and those whose goods are on their way.</summary>
    private async Task<(IReadOnlyList<ReorderLineDto> Lines, IReadOnlyList<Guid> Covered)> LinesAsync(CancellationToken ct)
    {
        if (_context.Stock is not { Available: true } stock)
        {
            throw new BizException(StockOff, "purchasing.Error.StockOff");
        }

        var below = await stock.BelowReorderLevelAsync(ct);
        if (below.Count == 0)
        {
            return ([], []);
        }

        // the stock counts every item that is low; whoever let one run out orders none of it
        var active = (await _context.Items.FindManyAsync([.. below.Select(i => i.ItemId)], ct)).Where(i => i.Status == ItemStatus.Active).Select(i => i.AppId).ToHashSet();
        below = [.. below.Where(i => active.Contains(i.ItemId))];
        List<Guid> ids = [.. below.Select(i => i.ItemId)];
        var way = (await _reader.OnOrderAsync(ids, ct)).ToDictionary(o => o.ItemId);
        var rows = await _conditions.RowsAsync(ids, null, ct);
        var conditions = rows.Select(r => r.Condition).ToLookup(c => c.ItemId);
        var gone = rows.Where(r => !r.SupplierUsable).Select(r => r.Condition.Id).ToHashSet();
        var currency = await _context.CurrencyAsync(ct);
        var (lines, covered) = (new List<ReorderLineDto>(), new List<Guid>());
        foreach (var item in below)
        {
            var source = ReorderRules.Choose(
                conditions[item.ItemId].Select(c => new ReorderSource(c.Id, c.Price, c.Currency, c.MinQuantity, c.LeadTimeDays, c.IsPreferred, c.SupplierBlocked || gone.Contains(c.Id))), currency);
            var condition = source is null ? null : conditions[item.ItemId].First(c => c.Id == source.Id);
            var (ordered, drafted) = way.TryGetValue(item.ItemId, out var known) ? (known.Ordered, known.Drafted) : (0m, 0m);
            var quantity = ReorderRules.Quantity(item.Available, item.ReorderLevel, item.TargetLevel, ordered + drafted, source?.MinQuantity ?? 0m);
            if (quantity == 0m)
            {
                covered.Add(item.ItemId);
                continue;
            }

            lines.Add(new ReorderLineDto
            {
                ItemId = item.ItemId,
                ItemNumber = item.ItemNumber,
                ItemName = item.ItemName,
                Unit = item.Unit,
                Available = item.Available,
                ReorderLevel = item.ReorderLevel,
                Target = ReorderRules.Target(item.ReorderLevel, item.TargetLevel),
                Ordered = ordered,
                Drafted = drafted,
                Quantity = quantity,
                SupplierId = condition?.SupplierId,
                SupplierName = condition?.SupplierName,
                Price = condition?.Price,
                Currency = condition?.Currency,
                Amount = condition is null ? null : Rounding.Commercial(quantity * condition.Price, 2),
                LeadTimeDays = condition?.LeadTimeDays,
            });
        }

        return ([.. lines.OrderBy(l => l.SupplierId is null).ThenBy(l => l.SupplierName, StringComparer.CurrentCultureIgnoreCase).ThenBy(l => l.ItemNumber, StringComparer.Ordinal)], covered);
    }
}
