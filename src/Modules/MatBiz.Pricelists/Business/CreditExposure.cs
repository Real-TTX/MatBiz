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
        // of one customer the database reads only that one: a check runs while the credits of the company are held
        var open = contact is { } one ? await scope.Receivables.OpenOfContactAsync(one, ct) : await scope.Receivables.OpenAsync(ct: ct);
        var known = open.Select(i => i.DocumentAppId).ToHashSet();
        var waiting = (contact is { } same ? await scope.Invoices.OpenOfContactAsync(same, ct) : await scope.Invoices.OpenAsync(ct: ct)).Where(i => i.Invoice.ContactAppId is not null && !known.Contains(i.Invoice.AppId)).ToList();
        var booked = waiting.Count == 0
            ? []
            : (await scope.Receivables.PaymentsOfAsync([.. waiting.Select(i => i.Invoice.AppId)], ct)).SelectMany(p => p.Allocations).Select(a => a.DocumentAppId).ToHashSet();
        return
        [
            .. open.Where(i => i.ContactAppId is not null).Select(i => new Amount(i.ContactAppId!.Value, i.Currency, i.Open)),
            .. waiting.Where(i => !booked.Contains(i.Invoice.AppId))
                .Select(i => new Amount(i.Invoice.ContactAppId!.Value, i.Invoice.Currency, i.Balance?.Open ?? i.Invoice.Payable)),
        ];
    }

    /// <summary>What of the orders no invoice has (<see cref="UnbilledAsync"/>); without the module invoicing everything ordered. A cancelled order has nothing.</summary>
    private async Task<IReadOnlyList<Amount>> OrdersAsync(Guid? contact, Guid? except, CancellationToken ct)
    {
        var bills = scope.IsOn(ModuleIds.Invoicing);
        var running = (await scope.Documents.OpenLinesAsync(
            new OpenLinesQuery(SalesDocuments.Order, bills ? InvoicingDocuments.Invoice : SalesDocuments.Delivery, _running) { ContactId = contact }, ct)).Where(l => l.DocumentId != except).ToList();
        var left = (bills ? await UnbilledAsync(running, contact, ct) : running.Select(l => (l.DocumentId, l.LineId, l.Quantity))).Where(l => l.Quantity != 0m).ToList();
        if (left.Count == 0)
        {
            return [];
        }

        var open = left.ToDictionary(l => l.LineId, l => l.Quantity);
        var orders = await scope.Documents.IssuedAsync(new IssuedDocumentQuery([SalesDocuments.Order], Ids: [.. left.Select(l => l.DocumentId).Distinct()]), ct);
        return
        [
            .. orders.Where(o => o.ContactId is not null).Select(o => new Amount(
                o.ContactId!.Value,
                o.Currency,
                CreditRules.Unbilled(
                    o.Totals.Gross,
                    o.PriceMode,
                    [.. o.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => new CreditLine(l.Amount, l.TaxPercent, l.Quantity, open.GetValueOrDefault(l.Id)))]))),
        ];
    }

    /// <summary>
    /// What no invoice has of each order line: of a running order from everything ordered, of a completed one from what was delivered, at most what was ordered. An invoice counts with all its pieces
    /// as long as it stands, whether it was made from the order or from a delivery note: what a credit note took back is settled there and does not come back to the order,
    /// but the pieces of a cancelled invoice do. A draft of an invoice takes nothing off, for it may never be issued.
    /// </summary>
    private async Task<IEnumerable<(Guid DocumentId, Guid LineId, decimal Quantity)>> UnbilledAsync(IReadOnlyList<DocumentOpenLine> running, Guid? contact, CancellationToken ct)
    {
        var completed = await CompletedAsync(running.Select(l => l.DocumentId).ToHashSet(), contact, ct);
        var lines = running.Select(l => l.LineId).Concat(completed.Select(l => l.LineId)).ToList();
        var notes = await scope.Documents.TakingsAsync(lines, SalesDocuments.Delivery, ct);
        var orderLine = notes.ToDictionary(n => n.LineId, n => n.SourceLineId);
        var delivered = Sum(notes, n => n.SourceLineId);
        var billed = Sum(await scope.Documents.TakingsAsync([.. lines, .. orderLine.Keys], InvoicingDocuments.Invoice, ct), i => orderLine.GetValueOrDefault(i.SourceLineId, i.SourceLineId));
        return running.Select(l => (l.DocumentId, l.LineId, Left(l.Quantity, billed.GetValueOrDefault(l.LineId))))
            .Concat(completed.Select(l => (l.DocumentId, l.LineId, Left(Ordered(delivered.GetValueOrDefault(l.LineId), l.Quantity), billed.GetValueOrDefault(l.LineId)))));

        static Dictionary<Guid, decimal> Sum(IEnumerable<DocumentTaking> takings, Func<DocumentTaking, Guid> line) => takings.GroupBy(line).ToDictionary(g => g.Key, g => g.Sum(t => t.Quantity));

        // what was delivered beyond the order can never be billed from it (W-02), so it is not owed either
        static decimal Ordered(decimal delivered, decimal ordered) => ordered >= 0m ? Math.Min(delivered, ordered) : Math.Max(delivered, ordered);

        // more billed than there is leaves nothing; a deduction has a quantity below 0
        static decimal Left(decimal all, decimal billed) => all >= 0m ? Math.Max(0m, all - billed) : Math.Min(0m, all - billed);
    }

    /// <summary>
    /// The lines of the completed orders that may have something delivered but not billed: those with a delivery note an invoice did not take whole. Not every order ever
    /// completed is read.
    /// </summary>
    private async Task<IReadOnlyList<DocumentOpenLine>> CompletedAsync(HashSet<Guid> running, Guid? contact, CancellationToken ct)
    {
        var notes = (await scope.Documents.OpenLinesAsync(new OpenLinesQuery(SalesDocuments.Delivery, InvoicingDocuments.Invoice, [DeliveryStates.Issued]) { ContactId = contact }, ct))
            .Where(l => l.Quantity != l.Taken).Select(l => l.DocumentId).Distinct().ToList();
        if (notes.Count == 0)
        {
            return [];
        }

        var orders = (await scope.Documents.OriginsAsync(notes, ct)).Where(o => o.TypeId == SalesDocuments.Order && !running.Contains(o.Id)).Select(o => o.Id).Distinct().ToList();
        return orders.Count == 0
            ? []
            : await scope.Documents.OpenLinesAsync(new OpenLinesQuery(SalesDocuments.Order, InvoicingDocuments.Invoice, [OrderStates.Completed]) { DocumentIds = orders }, ct);
    }

    private sealed record Amount(Guid Contact, string Currency, decimal Value);
}
