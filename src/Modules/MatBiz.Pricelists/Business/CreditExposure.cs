using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Sales;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Pricing;
using MatBiz.Kernel.Documents;

namespace MatBiz.Pricelists.Business;

/// <summary>What stands against the credit of one customer; null is what nobody knows, never 0.</summary>
/// <param name="OpenItems">The open items in the currency of the company, less credits; null while the module payments is off.</param>
/// <param name="OpenOrders">The confirmed orders not billed yet in that currency; null while the module sales is off.</param>
/// <param name="Others">The same in every other currency something is open in.</param>
internal sealed record Exposure(decimal? OpenItems, decimal? OpenOrders, IReadOnlyList<CreditCurrencyDto> Others)
{
    /// <summary>What is known to be open.</summary>
    public decimal Used => (OpenItems ?? 0m) + (OpenOrders ?? 0m);

    /// <summary>Whether <see cref="Used"/> is everything.</summary>
    public bool IsComplete => OpenItems is not null && OpenOrders is not null && Others.Count == 0;
}

/// <summary>
/// Adds up what customers owe and what is ordered but not billed: a piece counts once, on its order until an invoice has it, then as an open item. Everything is read
/// as MatBiz itself, for a limit counts every document, whatever the one who acts may read; what comes of it shows only to whoever may see credits.
/// </summary>
internal sealed class CreditExposure(PricelistsScope scope)
{
    private static readonly string[] _running = [OrderStates.Confirmed, OrderStates.PartlyDelivered, OrderStates.Delivered];

    /// <summary>The credit of a customer without anything open.</summary>
    public Exposure Nothing => new(scope.Receivables.Available ? 0m : null, scope.IsOn(ModuleIds.Sales) ? 0m : null, []);

    /// <summary>What is open of <paramref name="contact"/> (null: of every customer), without the order <paramref name="except"/>; customers with nothing are left out.</summary>
    public async Task<IReadOnlyDictionary<Guid, Exposure>> ReadAsync(Guid? contact, Guid? except, CancellationToken ct)
    {
        var home = await scope.CurrencyAsync(ct);
        using (scope.AsSystem())
        {
            // the orders first: an invoice issued in between counts twice for a moment, never not at all
            var orders = scope.IsOn(ModuleIds.Sales) ? await OrdersAsync(contact, except, ct) : null;
            var items = scope.Receivables.Available ? await ItemsAsync(contact, ct) : null;
            var contacts = (orders ?? []).Concat(items ?? []).Select(a => a.Contact).Distinct();
            var (byOrder, byItem) = (orders?.ToLookup(a => a.Contact), items?.ToLookup(a => a.Contact));
            return contacts.ToDictionary(id => id, id => Of(home, byItem?[id], byOrder?[id]));
        }
    }

    private static Exposure Of(string home, IEnumerable<Amount>? items, IEnumerable<Amount>? orders)
    {
        var (byItem, byOrder) = (Sums(items), Sums(orders));
        return new Exposure(
            byItem is null ? null : byItem.GetValueOrDefault(home),
            byOrder is null ? null : byOrder.GetValueOrDefault(home),
            [
                .. (byItem?.Keys ?? Enumerable.Empty<string>()).Union(byOrder?.Keys ?? Enumerable.Empty<string>()).Where(c => c != home).Order(StringComparer.Ordinal)
                    .Select(c => new CreditCurrencyDto(c, byItem?.GetValueOrDefault(c), byOrder?.GetValueOrDefault(c)))
                    .Where(c => c.OpenItems is not (null or 0m) || c.OpenOrders is not (null or 0m)),
            ]);
    }

    private static Dictionary<string, decimal>? Sums(IEnumerable<Amount>? amounts) =>
        amounts?.GroupBy(a => a.Currency, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(a => a.Value), StringComparer.Ordinal);

    /// <summary>The open items, and the invoices the payments have not heard of yet.</summary>
    private async Task<IReadOnlyList<Amount>> ItemsAsync(Guid? contact, CancellationToken ct)
    {
        var open = await scope.Receivables.OpenAsync(ct: ct);
        var known = open.Select(i => i.DocumentAppId).ToHashSet();
        var waiting = (await scope.Invoices.OpenAsync(ct: ct)).Where(i => i.Invoice.ContactAppId is not null && !known.Contains(i.Invoice.AppId)).ToList();
        var booked = waiting.Count == 0
            ? []
            : (await scope.Receivables.PaymentsOfAsync([.. waiting.Select(i => i.Invoice.AppId)], ct)).SelectMany(p => p.Allocations).Select(a => a.DocumentAppId).ToHashSet();
        return
        [
            .. open.Where(i => i.ContactAppId is { } c && (contact is null || c == contact)).Select(i => new Amount(i.ContactAppId!.Value, i.Currency, i.Open)),
            .. waiting.Where(i => !booked.Contains(i.Invoice.AppId) && (contact is null || i.Invoice.ContactAppId == contact))
                .Select(i => new Amount(i.Invoice.ContactAppId!.Value, i.Invoice.Currency, i.Balance?.Open ?? i.Invoice.Payable)),
        ];
    }

    /// <summary>
    /// What of the orders no invoice has: of a running one everything ordered, of a completed one only what was delivered. A cancelled one has nothing, and a draft of an
    /// invoice takes nothing off, for it may never be issued.
    /// </summary>
    private async Task<IReadOnlyList<Amount>> OrdersAsync(Guid? contact, Guid? except, CancellationToken ct)
    {
        var bills = scope.IsOn(ModuleIds.Invoicing);
        var target = bills ? InvoicingDocuments.Invoice : SalesDocuments.Delivery;
        var running = (await scope.Documents.OpenLinesAsync(new OpenLinesQuery(SalesDocuments.Order, target, _running) { ContactId = contact }, ct)).Where(l => l.DocumentId != except).ToList();
        var left = running.GroupBy(l => l.DocumentId)
            .ToDictionary(o => o.Key, o => o.ToDictionary(l => l.LineId, l => bills ? l.Quantity - l.Taken : l.Quantity));
        foreach (var done in left.Where(o => o.Value.Values.All(q => q == 0m)).Select(o => o.Key).ToList())
        {
            left.Remove(done);
        }

        if (bills)
        {
            await AddDeliveredAsync(left, running.Select(l => l.DocumentId).ToHashSet(), contact, ct);
        }

        if (left.Count == 0)
        {
            return [];
        }

        var orders = await scope.Documents.IssuedAsync(new IssuedDocumentQuery([SalesDocuments.Order], Ids: [.. left.Keys]), ct);
        return
        [
            .. orders.Where(o => o.ContactId is not null).Select(o => new Amount(
                o.ContactId!.Value,
                o.Currency,
                CreditRules.Unbilled(
                    o.Totals.Gross,
                    o.PriceMode,
                    [.. o.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => new CreditLine(l.Amount, l.TaxPercent, l.Quantity, left[o.Id].GetValueOrDefault(l.Id)))]))),
        ];
    }

    /// <summary>Adds the pieces of completed orders that were delivered and are on no invoice.</summary>
    private async Task AddDeliveredAsync(Dictionary<Guid, Dictionary<Guid, decimal>> left, IReadOnlySet<Guid> running, Guid? contact, CancellationToken ct)
    {
        var delivered = (await scope.Documents.OpenLinesAsync(new OpenLinesQuery(SalesDocuments.Delivery, InvoicingDocuments.Invoice, [DeliveryStates.Issued]) { ContactId = contact }, ct))
            .Where(l => l.Open + l.Drafted != 0m).ToList();
        if (delivered.Count == 0)
        {
            return;
        }

        var open = delivered.ToDictionary(l => l.LineId, l => l.Open + l.Drafted);
        var notes = delivered.Select(l => l.DocumentId).Distinct().ToList();
        var origins = (await scope.Documents.OriginsAsync(notes, ct)).Where(o => o.TypeId == SalesDocuments.Order && !running.Contains(o.Id)).ToLookup(o => o.DocumentId, o => o.Id);
        if (origins.Count == 0)
        {
            return;
        }

        foreach (var note in await scope.Documents.IssuedAsync(new IssuedDocumentQuery([SalesDocuments.Delivery], Ids: [.. origins.Select(o => o.Key)]), ct))
        {
            var order = origins[note.Id].First();
            var lines = left.TryGetValue(order, out var known) ? known : left[order] = [];
            foreach (var line in note.Lines.Where(l => l.SourceLineId is not null && open.ContainsKey(l.Id)))
            {
                lines[line.SourceLineId!.Value] = lines.GetValueOrDefault(line.SourceLineId.Value) + open[line.Id];
            }
        }
    }

    private sealed record Amount(Guid Contact, string Currency, decimal Value);
}
