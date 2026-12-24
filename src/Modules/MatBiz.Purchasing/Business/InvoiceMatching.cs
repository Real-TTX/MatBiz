using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>The line of an order a line of an invoice is for.</summary>
/// <param name="OrderId">The order.</param>
/// <param name="OrderLineId">Its line.</param>
internal sealed record OrderLineRef(Guid OrderId, Guid OrderLineId);

/// <summary>A line of an invoice held against the line of the order it is for.</summary>
/// <param name="Line">The line.</param>
/// <param name="Order">The line of the order with what came of it; null for none.</param>
/// <param name="Billed">What other approved documents billed of it.</param>
/// <param name="UnitPrice">The net price of a unit on the invoice, after every discount.</param>
/// <param name="OrderPrice">The same on the order; null for an order in another currency.</param>
/// <param name="Result">What the comparison says.</param>
/// <param name="IsDeviation">Whether it takes a reason to approve it.</param>
internal sealed record ComparedLine(
    DocumentLineDto Line, DocumentOpenLine? Order, decimal Billed, decimal UnitPrice, decimal? OrderPrice, InvoiceMatchResult Result, bool IsDeviation);

/// <summary>
/// Holds the lines of supplier invoices against the orders and what came (W-04): proposes which line of an order each is for, and compares quantity and price
/// (<see cref="InvoiceMatchRules"/>). It works with whatever connection the caller gives it, so an approval sees what it holds. Prices of orders and quantities
/// of receipts are read whatever the one who acts may read of them: the comparison is what they are asked to judge.
/// </summary>
internal sealed class InvoiceMatching(PurchasingContext context)
{
    /// <summary>What a supplier may still bill: claims older than that are barred (three years and the rest of the year, sections 195 and 199 BGB).</summary>
    private const int YearsBack = 4;

    /// <summary>A number of an order is looked for inside a longer text only from this length on.</summary>
    private const int LeastReference = 4;

    /// <summary>The states of an order something can be billed of: of a cancelled one what came before.</summary>
    private static readonly string[] Billable =
        [PurchaseOrderStates.Ordered, PurchaseOrderStates.PartiallyReceived, PurchaseOrderStates.Received, PurchaseOrderStates.Cancelled];

    /// <summary>How far the price may be from the order, in percent.</summary>
    public decimal PriceTolerance => context.Settings.GetDecimal(PurchasingModule.PriceToleranceKey, 1m);

    /// <summary>How much more than what came may be billed, in units.</summary>
    public decimal QuantityTolerance => context.Settings.GetDecimal(PurchasingModule.QuantityToleranceKey, 0m);

    /// <summary>The lines of all orders of <paramref name="supplier"/> something may still be billed of, the oldest order first.</summary>
    public async Task<IReadOnlyList<DocumentOpenLine>> OrderLinesAsync(Guid supplier, CancellationToken ct)
    {
        var since = (await context.TodayAsync(ct)).AddYears(-YearsBack);
        return await OpenAsync(new OpenLinesQuery(PurchasingDocuments.Order, PurchasingDocuments.Receipt, Billable) { ContactId = supplier, Since = since }, ct);
    }

    /// <summary>The lines of <paramref name="orders"/>.</summary>
    public async Task<IReadOnlyList<DocumentOpenLine>> OrderLinesAsync(IReadOnlyCollection<Guid> orders, CancellationToken ct) => orders.Count == 0
        ? []
        : await OpenAsync(new OpenLinesQuery(PurchasingDocuments.Order, PurchasingDocuments.Receipt, Billable) { DocumentIds = orders }, ct);

    /// <summary>A line without an item of its own is about the one that was ordered, once somebody or MatBiz said which line of an order it is for.</summary>
    public async Task<IReadOnlyList<PurchaseInvoiceEventLine>> WithItemsAsync(
        IReadOnlyList<PurchaseInvoiceEventLine> lines, IReadOnlyDictionary<Guid, OrderLineRef> matches, CancellationToken ct)
    {
        var orders = lines.Where(l => l.ItemId is null).Select(l => matches.GetValueOrDefault(l.LineId)?.OrderId).OfType<Guid>().Distinct().ToList();
        if (orders.Count == 0)
        {
            return lines;
        }

        var ordered = (await OrderLinesAsync(orders, ct)).Where(l => l.ItemId is not null).ToDictionary(l => l.LineId);
        return
        [
            .. lines.Select(l => l.ItemId is null && l.OrderLineId is { } id && ordered.TryGetValue(id, out var order) ? l with { ItemId = order.ItemId, ItemNumber = order.ItemNumber } : l),
        ];
    }

    /// <summary>What approved documents but <paramref name="except"/> billed of <paramref name="orderLines"/>, credit notes taken off.</summary>
    public static async Task<Dictionary<Guid, decimal>> BilledAsync(PurchasingDbContext db, IReadOnlyCollection<Guid> orderLines, Guid? except, CancellationToken ct)
    {
        var ids = orderLines.Select(id => (Guid?)id).ToList();
        return ids.Count == 0
            ? []
            : await db.InvoiceLineMatch.AsNoTracking()
                .Where(m => m.Approved && ids.Contains(m.OrderLineId) && m.InvoiceAppId != except)
                .GroupBy(m => m.OrderLineId!.Value)
                .Select(g => new { g.Key, Quantity = g.Sum(m => m.Quantity) })
                .ToDictionaryAsync(g => g.Key, g => g.Quantity, ct);
    }

    /// <summary>
    /// Holds the item lines of <paramref name="invoice"/> against <paramref name="matches"/>. Several lines for one line of an order count together.
    /// </summary>
    public async Task<IReadOnlyList<ComparedLine>> CompareAsync(DocumentDto invoice, PurchasingDbContext db, IReadOnlyDictionary<Guid, OrderLineRef> matches, CancellationToken ct)
    {
        var items = Items(invoice);
        var orderIds = items.Select(l => matches.GetValueOrDefault(l.Id)?.OrderId).OfType<Guid>().Distinct().ToList();
        var orderLines = (await OrderLinesAsync(orderIds, ct)).ToDictionary(l => l.LineId);
        var billed = await BilledAsync(db, [.. orderLines.Keys], invoice.Id, ct);
        var profile = await context.Taxes.ForCompanyAsync(ct);
        var agreed = new Dictionary<Guid, decimal>();
        using (context.ReadOrders())
        {
            foreach (var id in orderIds)
            {
                if (await context.Documents.GetAsync(id, ct) is { } order && string.Equals(order.Currency, invoice.Currency, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var (line, price) in UnitPrices(order, profile))
                    {
                        agreed[line] = price;
                    }
                }
            }
        }

        DocumentOpenLine? OrderOf(DocumentLineDto line) => matches.GetValueOrDefault(line.Id) is { } match ? orderLines.GetValueOrDefault(match.OrderLineId) : null;
        var together = items.Select(l => (Line: l, Order: OrderOf(l))).Where(l => l.Order is not null).GroupBy(l => l.Order!.LineId).ToDictionary(g => g.Key, g => g.Sum(l => l.Line.Quantity));
        var prices = UnitPrices(invoice, profile);
        var ordered = together.Count > 0 || await NamesOrderAsync(invoice, ct);
        return
        [
            .. items.Select(line =>
            {
                var order = OrderOf(line);
                var before = order is null ? 0m : billed.GetValueOrDefault(order.LineId);
                decimal? price = order is not null && agreed.TryGetValue(order.LineId, out var known) ? known : null;
                var result = InvoiceMatchRules.Check(
                    order is null ? null : new InvoiceMatchFacts { Quantity = together[order.LineId], BilledBefore = before, Received = order.Taken, UnitPrice = prices[line.Id], OrderPrice = line.Quantity == 0m ? null : price },
                    PriceTolerance,
                    QuantityTolerance);

                // what asks for no money (a discount, a free piece, a credit) needs no order
                var deviates = InvoiceMatchRules.IsDeviation(result, ordered) && !(result == InvoiceMatchResult.NoOrder && line.Amount <= 0m);
                return new ComparedLine(line, order, before, prices[line.Id], price, result, deviates);
            }),
        ];
    }

    /// <summary>
    /// Which line of an order each item line of <paramref name="invoice"/> is for: what it was made from, else the line of the supplier's orders with the same
    /// item, the supplier's or our number, or the same name; first in the orders the invoice names. Of several the one with exactly that quantity left, then
    /// the oldest with enough left. What a person <paramref name="chosen"/> stays; a line nothing fits is not in the answer.
    /// </summary>
    public async Task<Dictionary<Guid, OrderLineRef>> ProposeAsync(DocumentDto invoice, PurchasingDbContext db, IReadOnlyDictionary<Guid, OrderLineRef?> chosen, CancellationToken ct)
    {
        var found = new Dictionary<Guid, OrderLineRef>();
        if (invoice.ContactId is not { } supplier)
        {
            return found;
        }

        var orderLines = await OrderLinesAsync(supplier, ct);
        if (orderLines.Count == 0)
        {
            return found;
        }

        var billed = await BilledAsync(db, [.. orderLines.Select(l => l.LineId)], invoice.Id, ct);
        var used = new Dictionary<Guid, decimal>();
        void Take(Guid line, Guid order, Guid orderLine, decimal quantity)
        {
            found[line] = new OrderLineRef(order, orderLine);
            used[orderLine] = used.GetValueOrDefault(orderLine) + quantity;
        }

        var byId = orderLines.ToDictionary(l => l.LineId);
        var open = Items(invoice).Where(l => l.Quantity != 0m && !chosen.ContainsKey(l.Id)).ToList();
        foreach (var line in Items(invoice))
        {
            if (chosen.GetValueOrDefault(line.Id) is { } match)
            {
                used[match.OrderLineId] = used.GetValueOrDefault(match.OrderLineId) + line.Quantity;
            }
        }

        // a line made from a goods receipt (or an order) is for the line that one came from
        if (open.Any(l => l.SourceLineId is not null))
        {
            var sources = await SourcesAsync(invoice.Id, ct);
            foreach (var line in open.Where(l => l.SourceLineId is not null).ToList())
            {
                var source = byId.ContainsKey(line.SourceLineId!.Value) ? line.SourceLineId : sources.GetValueOrDefault(line.SourceLineId.Value);
                if (source is { } from && byId.TryGetValue(from, out var order))
                {
                    Take(line.Id, order.DocumentId, order.LineId, line.Quantity);
                    open.Remove(line);
                }
            }
        }

        // what is left to bill of a line: what came, and only when that is billed what is still to come; of a credit note what was billed
        decimal Came(DocumentOpenLine l) => l.Taken - billed.GetValueOrDefault(l.LineId) - used.GetValueOrDefault(l.LineId);
        decimal Rest(DocumentOpenLine l, bool back) => back
            ? billed.GetValueOrDefault(l.LineId) + used.GetValueOrDefault(l.LineId)
            : Came(l) is > 0m and var came ? came
            : l.Phase == DocumentPhase.Cancelled ? 0m
            : l.Quantity - billed.GetValueOrDefault(l.LineId) - used.GetValueOrDefault(l.LineId);

        var named = Named(invoice, orderLines);
        var corrected = await CorrectedAsync(invoice, db, ct);
        foreach (var line in open)
        {
            var (back, wanted) = (line.Quantity < 0m, Math.Abs(line.Quantity));
            var pool = orderLines.Where(l => Rest(l, back) > 0m).ToList();
            if (back && corrected.Count > 0)
            {
                pool = [.. pool.Where(l => corrected.Contains(l.LineId))];
            }
            else if (named.Count > 0)
            {
                pool = [.. pool.Where(l => named.Contains(l.DocumentId))];
            }

            var same = Same(line, pool);
            if (same.Count == 0 && named.Count > 0 && pool.Where(l => Rest(l, back) == wanted).ToList() is [var only])
            {
                // the invoice names the order, and only one of its lines has this quantity left
                same = [only];
            }

            if (same.Count == 0 && !back)
            {
                // the goods were ordered, but all of them are billed: that is what the comparison has to say, not "no order"; without a number of an order the
                // newest one something was billed of
                same = Same(line, named.Count > 0
                    ? [.. orderLines.Where(l => named.Contains(l.DocumentId))]
                    : [.. orderLines.Where(l => billed.GetValueOrDefault(l.LineId) + used.GetValueOrDefault(l.LineId) > 0m).Reverse()]);
            }

            var best = same.FirstOrDefault(l => Rest(l, back) == wanted) ?? same.FirstOrDefault(l => Rest(l, back) >= wanted) ?? same.MaxBy(l => Rest(l, back));
            if (best is not null)
            {
                Take(line.Id, best.DocumentId, best.LineId, line.Quantity);
            }
        }

        return found;
    }

    /// <summary>
    /// Our items of the lines of a paper by what was ordered: the line of the supplier's orders (those the paper names, when it names one) with the same number of
    /// the supplier, our number or the same name, as long as all of them are one item. <paramref name="known"/> are the lines whose item is found already.
    /// </summary>
    public async Task<Dictionary<int, Guid>> ItemsOfOrdersAsync(ReadInvoiceDto read, Guid supplier, IReadOnlyCollection<int> known, CancellationToken ct)
    {
        var found = new Dictionary<int, Guid>();
        if (known.Count == read.Lines.Count)
        {
            return found;
        }

        var pool = (await OrderLinesAsync(supplier, ct)).Where(l => l.ItemId is not null).ToList();
        if (pool.Where(l => Names(read.OrderReference, l)).ToList() is { Count: > 0 } named)
        {
            pool = named;
        }

        for (var i = 0; i < read.Lines.Count; i++)
        {
            if (!known.Contains(i) && Same(null, read.Lines[i].SellerSku, read.Lines[i].Name, pool).Select(l => l.ItemId!.Value).Distinct().ToList() is [var only])
            {
                found[i] = only;
            }
        }

        return found;
    }

    /// <summary>
    /// The documents an invoice with <paramref name="matches"/> is for: its orders, and of their goods receipts those whose goods it bills (the oldest first,
    /// after what is billed already).
    /// </summary>
    public async Task<IReadOnlyList<Guid>> SourcesOfAsync(DocumentDto invoice, PurchasingDbContext db, IReadOnlyDictionary<Guid, OrderLineRef> matches, CancellationToken ct)
    {
        var wanted = Items(invoice).Where(l => matches.ContainsKey(l.Id)).GroupBy(l => matches[l.Id].OrderLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        var billed = await BilledAsync(db, wanted.Keys, invoice.Id, ct);
        IReadOnlyList<DocumentTaking> takings;
        using (context.ReadOrders())
        {
            takings = await context.Documents.TakingsAsync(wanted.Keys, PurchasingDocuments.Receipt, ct);
        }

        var sources = matches.Values.Select(m => m.OrderId).ToHashSet();
        foreach (var line in takings.GroupBy(t => t.SourceLineId))
        {
            var before = billed.GetValueOrDefault(line.Key);
            var (from, to) = wanted[line.Key] >= 0m ? (before, before + wanted[line.Key]) : (before + wanted[line.Key], before);
            var at = 0m;
            foreach (var taking in line)
            {
                if (taking.Quantity > 0m && at < to && at + taking.Quantity > from)
                {
                    sources.Add(taking.DocumentId);
                }

                at += taking.Quantity;
            }
        }

        return [.. sources];
    }

    /// <summary>What a comparison says, as a sentence.</summary>
    public string TextOf(ComparedLine line)
    {
        var language = context.Actor.Language;
        return line.Result switch
        {
            InvoiceMatchResult.PriceDeviation => Text.In(language, "purchasing.Match.Price", PurchasingText.Money(line.UnitPrice, language), PurchasingText.Money(line.OrderPrice ?? 0m, language)),
            InvoiceMatchResult.QuantityDeviation when line.Line.Quantity < 0m =>
                Text.In(language, "purchasing.Match.Credit", PurchasingText.Quantity(-line.Line.Quantity, language), PurchasingText.Quantity(line.Billed, language)),
            InvoiceMatchResult.QuantityDeviation =>
                Text.In(language, "purchasing.Match.Quantity", PurchasingText.Quantity(line.Billed + line.Line.Quantity, language), PurchasingText.Quantity(line.Order!.Taken, language)),
            InvoiceMatchResult.NotReceived => Text.In(language, "purchasing.Match.NotReceived"),
            InvoiceMatchResult.NoOrder => Text.In(language, "purchasing.Match.NoOrder"),
            _ => Text.In(language, "purchasing.Match.Ok"),
        };
    }

    /// <summary>
    /// What is to be said of the price of a line whose quantity is the graver finding (nothing came yet, more than came): both need a reason, and whoever approves
    /// must know of both. Null when the price is the agreed one or nobody can compare it.
    /// </summary>
    public string? PriceBesideOf(ComparedLine line) =>
        line is { Result: InvoiceMatchResult.NotReceived or InvoiceMatchResult.QuantityDeviation, Line.Quantity: > 0m, OrderPrice: { } agreed }
        && !InvoiceMatchRules.PriceFits(line.UnitPrice, agreed, line.Line.Quantity, PriceTolerance)
            ? TextOf(line with { Result = InvoiceMatchResult.PriceDeviation })
            : null;

    internal static List<DocumentLineDto> Items(DocumentDto document) => [.. document.Lines.Where(l => l.Kind == DocumentLineKind.Item)];

    /// <summary>
    /// The net price of a unit of every item line after the discounts of the line and of the document. Where the supplier wrote the amount of the line, that
    /// counts; the tax a company owes itself is in no price.
    /// </summary>
    internal static Dictionary<Guid, decimal> UnitPrices(DocumentDto document, TaxProfile profile) =>
        Items(document).ToDictionary(
            l => l.Id,
            l => PurchaseCost.PerUnit(
                l.StatedAmount is { } amount && l.Quantity != 0m ? amount / l.Quantity : l.UnitPrice,
                l.StatedAmount is not null && l.Quantity != 0m ? 0m : l.DiscountPercent,
                document.PriceMode,
                profile.Case(l.TaxCase)?.SelfAssessed == true ? 0m : l.TaxPercent,
                document.Totals.LinesTotal,
                document.Totals.Discount));

    private async Task<IReadOnlyList<DocumentOpenLine>> OpenAsync(OpenLinesQuery query, CancellationToken ct)
    {
        using var read = context.ReadOrders();
        return [.. (await context.Documents.OpenLinesAsync(query, ct)).OrderBy(l => l.DocumentDate).ThenBy(l => l.Number, StringComparer.Ordinal).ThenBy(l => l.Position)];
    }

    /// <summary>Whether <paramref name="invoice"/> names an order of its supplier: then a line that is for none of its lines is one nobody ordered.</summary>
    public async Task<bool> NamesOrderAsync(DocumentDto invoice, CancellationToken ct) =>
        invoice.ContactId is { } supplier && PurchaseReader.TextOf(invoice.Fields, PurchasingDocuments.OrderReference) is not null
        && Named(invoice, await OrderLinesAsync(supplier, ct)).Count > 0;

    /// <summary>The orders the invoice names, among those of the supplier.</summary>
    private static HashSet<Guid> Named(DocumentDto invoice, IReadOnlyList<DocumentOpenLine> orderLines) =>
        [.. orderLines.DistinctBy(l => l.DocumentId).Where(l => Names(invoice, l)).Select(l => l.DocumentId)];

    /// <summary>Whether <paramref name="invoice"/> names the order of <paramref name="line"/>: our number, or the one the supplier confirmed it with.</summary>
    internal static bool Names(DocumentDto invoice, DocumentOpenLine line) => Names(PurchaseReader.TextOf(invoice.Fields, PurchasingDocuments.OrderReference), line);

    private static bool Names(string? reference, DocumentOpenLine line) =>
        Says(reference, line.Number) || (Key(PurchaseReader.TextOf(line.Fields, PurchasingDocuments.SupplierReference)) is { Length: > 0 } confirmation && Key(reference) == confirmation);

    /// <summary>Whether <paramref name="text"/> is the number, whatever its signs, or has it as a word of its own ("B-2026-0012 of 3 March", not "B-2026-00123").</summary>
    private static bool Says(string? text, string? number)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(number))
        {
            return false;
        }

        if (Key(text) == Key(number))
        {
            return true;
        }

        var at = number.Length < LeastReference ? -1 : text.IndexOf(number, StringComparison.OrdinalIgnoreCase);
        return at >= 0 && (at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (at + number.Length == text.Length || !char.IsLetterOrDigit(text[at + number.Length]));
    }

    /// <summary>The lines of orders the invoice was for that a credit note names.</summary>
    private static async Task<HashSet<Guid>> CorrectedAsync(DocumentDto document, PurchasingDbContext db, CancellationToken ct)
    {
        if (document.TypeId != PurchasingDocuments.CreditNote || SupplierNumber.Key(PurchaseReader.TextOf(document.Fields, PurchasingDocuments.InvoiceReference)) is not { } key)
        {
            return [];
        }

        var supplier = document.ContactId;
        var invoices = db.SupplierInvoice.AsNoTracking().Where(i => i.SupplierId == supplier && i.TypeId == PurchasingDocuments.Invoice && i.NumberKey == key && !i.Cancelled).Select(i => i.DocumentAppId);
        return [.. await db.InvoiceLineMatch.AsNoTracking().Where(m => m.Approved && m.OrderLineId != null && invoices.Contains(m.InvoiceAppId)).Select(m => m.OrderLineId!.Value).ToListAsync(ct)];
    }

    /// <summary>The lines of <paramref name="pool"/> that are about the same thing: the item, else a number, else the name.</summary>
    private static List<DocumentOpenLine> Same(DocumentLineDto line, List<DocumentOpenLine> pool) =>
        Same(line.ItemId, PurchaseReader.TextOf(line.Fields, PurchasingDocuments.SupplierSku), line.Name, pool);

    private static List<DocumentOpenLine> Same(Guid? itemId, string? supplierSku, string? called, List<DocumentOpenLine> pool)
    {
        if (itemId is { } item && pool.Where(l => l.ItemId == item).ToList() is { Count: > 0 } items)
        {
            return items;
        }

        var sku = Key(supplierSku);
        if (sku.Length > 0 && pool.Where(l => Key(PurchaseReader.TextOf(l.LineFields, PurchasingDocuments.SupplierSku)) == sku || Key(l.ItemNumber) == sku).ToList() is { Count: > 0 } numbers)
        {
            return numbers;
        }

        var name = Key(called);
        return name.Length == 0 ? [] : [.. pool.Where(l => Key(l.Name) == name)];
    }

    /// <summary>The lines of the goods receipts the document was made from, with the line of the order each took from.</summary>
    private async Task<Dictionary<Guid, Guid?>> SourcesAsync(Guid invoice, CancellationToken ct)
    {
        using var read = context.ReadOrders();
        var lines = new Dictionary<Guid, Guid?>();
        foreach (var receipt in (await context.Documents.OriginsAsync([invoice], ct)).Where(o => o.TypeId == PurchasingDocuments.Receipt))
        {
            foreach (var line in (await context.Documents.GetAsync(receipt.Id, ct))?.Lines ?? [])
            {
                lines[line.Id] = line.SourceLineId;
            }
        }

        return lines;
    }

    private static string Key(string? text) => string.Concat((text ?? string.Empty).Where(char.IsLetterOrDigit)).ToUpperInvariant();
}

/// <summary>The number of a supplier as it is compared.</summary>
internal static class SupplierNumber
{
    /// <summary>The number without spaces and in capitals; null for none. Everything else stays: "2026-1" and "20261" are two invoices.</summary>
    public static string? Key(string? number)
    {
        var key = string.Concat((number ?? string.Empty).Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        return key.Length == 0 ? null : key.Length > Models.SupplierInvoice.NumberLength ? key[..Models.SupplierInvoice.NumberLength] : key;
    }
}

/// <summary>Numbers and days as the language writes them.</summary>
internal static class PurchasingText
{
    /// <summary>An amount of money without its currency: two places, more when a price has them.</summary>
    public static string Money(decimal amount, string language) => amount.ToString("#,0.00##", Kernel.Home.HomeClock.CultureOf(language));

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency, string language) => Kernel.Home.HomeClock.Money(amount, currency, Kernel.Home.HomeClock.CultureOf(language));

    public static string Quantity(decimal quantity, string language) => quantity.ToString("#,0.###", Kernel.Home.HomeClock.CultureOf(language));

    public static string Day(DateOnly day, string language) => day.ToString("d", Kernel.Home.HomeClock.CultureOf(language));
}
