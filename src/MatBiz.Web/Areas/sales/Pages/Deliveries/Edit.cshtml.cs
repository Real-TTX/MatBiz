using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Documents;
using MatBiz.Sales;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Deliveries;

/// <summary>
/// The editor of a delivery note (<c>/sales/Deliveries/Edit?id=</c>); a new one is made from an order. A line that takes more than there is says so, for
/// whoever may see the stock; it stops nothing.
/// </summary>
[RequireRight(SalesModule.DeliveriesRead)]
public sealed class EditModel(IServiceProvider services, IStockReader stock) : DocumentEditPage(services)
{
    protected override string TypeId => SalesDocuments.Delivery;

    protected override async Task<IReadOnlyDictionary<Guid, string>> LineNotesAsync(DocumentDto document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        var notes = new Dictionary<Guid, string>();
        var lines = document.Lines.Where(l => l is { Kind: DocumentLineKind.Item, ItemId: not null, Quantity: > 0m }).ToList();
        if (lines.Count == 0 || !stock.Available || !Actor.Has(StockRights.Read))
        {
            return notes;
        }

        // the same item on several lines takes from the same goods
        var there = (await stock.LevelsAsync([.. lines.Select(l => l.ItemId!.Value).Distinct()], ct)).ToDictionary(l => l.ItemId, l => l.OnHand);
        foreach (var item in lines.GroupBy(l => l.ItemId!.Value).Where(g => there.TryGetValue(g.Key, out var onHand) && g.Sum(l => l.Quantity) > onHand))
        {
            foreach (var line in item)
            {
                notes[line.Id] = T("sales.Delivery.StockShort", DocumentFormat.QuantityUnit(there[item.Key], line.Unit, Language));
            }
        }

        return notes;
    }
}
