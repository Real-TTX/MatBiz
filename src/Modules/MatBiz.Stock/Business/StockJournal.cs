using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>
/// <see cref="IStockJournal"/> while the module is on (E-02): the journal of an item for a module that follows it. It only reads. The order of the ids is the
/// order of the bookings: whoever books an item holds its row in <c>StockSetting</c> until the transaction ends.
/// </summary>
internal sealed class StockJournal(StockContext context, IDocuments documents) : IStockJournal
{
    private const int MaxEntries = 500;

    public bool Available => true;

    public bool LeavesWithOrder => context.Settings.GetBool(StockModule.BookSales) && context.Settings.Get(StockModule.IssueOn) == StockModule.IssueOnOrder;

    public async Task<StockPosition> PositionAsync(Guid itemId, CancellationToken ct = default)
    {
        if (context.Actor.CompanyId is null)
        {
            return new StockPosition(0, new Dictionary<Guid, decimal>());
        }

        // one statement, so the levels are those after the last movement it names
        var places = await context.Db.StockMovement.AsNoTracking().Where(m => m.ItemId == itemId)
            .GroupBy(m => m.LocationId).Select(g => new { Location = g.Key, Quantity = g.Sum(m => m.Quantity), Last = g.Max(m => m.Id) }).ToListAsync(ct);
        var used = places.Select(p => p.Location).ToList();
        var ids = await context.Db.Location.IgnoreQueryFilters([Kernel.Data.BizDbContext.SoftDeleteFilter]).AsNoTracking()
            .Where(l => used.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.AppId, ct);
        return new StockPosition(places.Select(p => p.Last).DefaultIfEmpty(0).Max(), places.Where(p => ids.ContainsKey(p.Location)).ToDictionary(p => ids[p.Location], p => p.Quantity));
    }

    public async Task<IReadOnlyList<StockJournalEntry>> AfterAsync(Guid itemId, long sequence, int max, CancellationToken ct = default)
    {
        if (context.Actor.CompanyId is not { } company)
        {
            return [];
        }

        var rows = await context.Db.StockMovement.IgnoreQueryFilters([Kernel.Data.BizDbContext.SoftDeleteFilter]).AsNoTracking()
            .Where(m => m.ItemId == itemId && m.Id > sequence).OrderBy(m => m.Id).Take(Math.Clamp(max, 1, MaxEntries))
            .Select(m => new
            {
                m.Id, m.AppId, m.ItemId, Location = m.Location!.AppId, m.Kind, m.Quantity, m.MovementDate, m.ReferenceType, m.ReferenceId, m.ReferenceLabel, m.EventId, m.Note, m.Extensions,
            }).ToListAsync(ct);
        var bookings = rows.Select(r => r.EventId).OfType<Guid>().Distinct().ToList();
        var reverses = await context.Db.StockBooking.AsNoTracking().Where(b => b.ReversalOf != null && bookings.Contains(b.Key)).ToDictionaryAsync(b => b.Key, b => b.ReversalOf, ct);
        var receipts = await ReceiptsAsync([.. rows.Where(r => r.ReferenceType == PurchasingDocuments.Order && r.EventId != null).Select(r => r.ReferenceId).OfType<Guid>().Distinct()], company, ct);
        return
        [
            .. rows.Select(r =>
            {
                // the journal names the order of a goods receipt; the goods are those of the receipt
                var receipt = r.EventId is { } key && receipts.TryGetValue(key, out var found) ? found : (Guid?)null;
                return new StockJournalEntry
                {
                    Sequence = r.Id,
                    MovementId = r.AppId,
                    ItemId = r.ItemId,
                    LocationId = r.Location,
                    Kind = r.Kind,
                    Quantity = r.Quantity,
                    MovementDate = r.MovementDate,
                    ReferenceType = r.ReferenceType,
                    ReferenceId = r.ReferenceId,
                    ReferenceLabel = r.ReferenceLabel,
                    DocumentType = receipt is null ? r.ReferenceType : PurchasingDocuments.Receipt,
                    DocumentId = receipt ?? r.ReferenceId,
                    Booking = r.EventId,
                    Reverses = r.EventId is { } booking ? reverses.GetValueOrDefault(booking) : null,
                    Note = r.Note,
                    Extensions = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(r.Extensions, BizJson.Options) ?? [],
                };
            }),
        ];
    }

    /// <summary>The goods receipts of the orders by the ids of their two bookings. They are looked up as the system: whoever follows the journal shows only what its reader may see.</summary>
    private async Task<Dictionary<Guid, Guid>> ReceiptsAsync(IReadOnlyList<Guid> orders, long company, CancellationToken ct)
    {
        var receipts = new Dictionary<Guid, Guid>();
        if (orders.Count == 0)
        {
            return receipts;
        }

        using var system = context.Host.RunAs(BizActor.System(company));
        foreach (var order in orders)
        {
            DocumentChainDto chain;
            try
            {
                chain = await documents.ChainAsync(order, ct);
            }
            catch (BizException)
            {
                // the order is gone, or its module off by now: the movement stays, with the order as its document
                continue;
            }

            foreach (var receipt in chain.Successors.Where(d => d.TypeId == PurchasingDocuments.Receipt))
            {
                foreach (var step in GoodsStock.StepsOf(receipt.Id))
                {
                    receipts[step] = receipt.Id;
                }
            }
        }

        return receipts;
    }
}
