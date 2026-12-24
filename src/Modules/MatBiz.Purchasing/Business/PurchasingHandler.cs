using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// What follows from a transition of an order or a goods receipt: its event in the outbox, in the transaction of the change. A goods receipt moves its order
/// to partly received, received or back, as a delivery note does with a sales order (W-02).
/// </summary>
internal sealed class PurchasingHandler(PurchasingContext context) : IDocumentTypeHandler
{
    /// <summary>A goods receipt whose goods the supplier billed is not taken back before the invoice is.</summary>
    public const string ReceiptBilled = "receipt_billed";

    public async Task OnTransitionAsync(DocumentTransitionContext transition, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(transition);
        if (transition.Type.Id == PurchasingDocuments.Receipt)
        {
            await ReceiptAsync(transition, ct);
            return;
        }

        // a cancelled order expects nothing more; what came of it stays, and so do its goods receipts
        var placed = transition.Transition.Action == PurchaseOrderActions.Place;
        transition.Publish(
            placed ? PurchasingEvents.OrderPlaced : PurchasingEvents.OrderCancelled,
            EventOf(transition.Document, placed ? PurchaseOrderStates.Ordered : transition.Transition.From, transition.Reason));
    }

    /// <summary>The state of an order by what came of its lines: nothing, a part, or all of every line.</summary>
    internal static string StateOf(IReadOnlyList<DocumentSourceLine> lines) =>
        lines.All(l => l.Taken == 0m) ? PurchaseOrderStates.Ordered
        : lines.All(l => l.Taken >= l.Quantity) ? PurchaseOrderStates.Received
        : PurchaseOrderStates.PartiallyReceived;

    private async Task ReceiptAsync(DocumentTransitionContext transition, CancellationToken ct)
    {
        var receipt = transition.Document;
        var reversed = transition.Transition.Action == ReceiptActions.Reverse;
        var source = await transition.SourceAsync(
            transition.Sources is [var one] ? one : throw new InvalidOperationException($"The goods receipt {receipt.Id} has no order."), ct);
        var state = StateOf(source.Lines);
        if (reversed && await IsBilledAsync(transition, source.Lines, ct))
        {
            throw new BizException(ReceiptBilled, "purchasing.Error.ReceiptBilled");
        }

        // the rest of a cancelled order is closed: taking back what came opens nothing any more
        if (source.Phase == DocumentPhase.Issued)
        {
            await transition.MoveSourceAsync(source.Id, state, ct);
        }

        var items = receipt.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.SourceLineId is not null && l.Quantity != 0m).ToList();
        var day = receipt.SupplyDate ?? receipt.DocumentDate;
        var location = LocationOf(receipt);
        var note = PurchaseReader.TextOf(receipt.Fields, PurchasingDocuments.DeliveryNote);
        if (reversed)
        {
            transition.Publish(PurchasingEvents.GoodsReversed, new GoodsReversedEvent
            {
                ReceiptId = receipt.Id,
                ReceiptNumber = receipt.Number,
                OrderId = source.Id,
                OrderNumber = source.Number,
                SupplierId = receipt.ContactId,
                SupplierName = receipt.Contact?.Name,
                ReceiptDate = day,
                DeliveryNote = note,
                LocationId = location,
                Reason = transition.Reason,
                Lines = [.. items.Select(l => new GoodsEventLine { OrderLineId = l.SourceLineId!.Value, ItemId = l.ItemId, Quantity = l.Quantity, Unit = l.Unit })],
            });
            return;
        }

        var costs = await CostsAsync(source.Id, ct);
        transition.Publish(PurchasingEvents.GoodsReceived, new GoodsReceivedEvent
        {
            ReceiptId = receipt.Id,
            ReceiptNumber = receipt.Number,
            OrderId = source.Id,
            OrderNumber = source.Number,
            SupplierId = receipt.ContactId,
            SupplierName = receipt.Contact?.Name,
            ReceiptDate = day,
            DeliveryNote = note,
            LocationId = location,
            Lines =
            [
                .. items.Select(l => new GoodsEventLine
                {
                    OrderLineId = l.SourceLineId!.Value, ItemId = l.ItemId, Quantity = l.Quantity, Unit = l.Unit, UnitCost = costs.TryGetValue(l.SourceLineId.Value, out var cost) ? cost : null,
                }),
            ],
            Complete = state == PurchaseOrderStates.Received,
        });
    }

    /// <summary>
    /// Whether approved invoices bill goods of this receipt (W-04): one was made from it, or without it less came of a line of the order than is billed.
    /// Both hold the order while they check, so an approval and a reversal at the same moment see each other.
    /// </summary>
    private async Task<bool> IsBilledAsync(DocumentTransitionContext transition, IReadOnlyList<DocumentSourceLine> left, CancellationToken ct)
    {
        if (await context.Documents.IsTakenAsync(transition.Document.Id, ct))
        {
            return true;
        }

        var lines = transition.Document.Lines.Where(l => l.Quantity != 0m).Select(l => l.SourceLineId).OfType<Guid>().ToHashSet();
        await using var db = await context.JoinAsync(transition.Connection, transition.Transaction, ct);
        var billed = await InvoiceMatching.BilledAsync(db, lines, null, ct);
        return left.Any(l => billed.GetValueOrDefault(l.Id) > l.Taken);
    }

    /// <summary>
    /// What a unit of each line of the order costs in the currency of the company; empty for an order in another one: MatBiz invents no rate, so the stock
    /// books the quantity and no value. Whoever books goods in need not be able to read the order.
    /// </summary>
    private async Task<Dictionary<Guid, decimal>> CostsAsync(Guid orderId, CancellationToken ct)
    {
        DocumentDto order;
        using (context.ReadOrders())
        {
            order = await context.Documents.GetAsync(orderId, ct) ?? throw new InvalidOperationException($"The order {orderId} is gone.");
        }

        if (!string.Equals(order.Currency, await context.CurrencyAsync(ct), StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        // the tax of a self-assessed case is owed to the tax office and in no price of the supplier: nothing to take out of a gross one
        var profile = await context.Taxes.ForCompanyAsync(ct);
        return order.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(
            l => l.Id,
            l => PurchaseCost.PerUnit(
                l.UnitPrice, l.DiscountPercent, order.PriceMode, profile.Case(l.TaxCase)?.SelfAssessed == true ? 0m : l.TaxPercent, order.Totals.LinesTotal, order.Totals.Discount));
    }

    internal static Guid? LocationOf(DocumentDto receipt) =>
        Guid.TryParse(PurchaseReader.TextOf(receipt.Fields, PurchasingDocuments.Location), out var location) ? location : null;

    private static PurchaseOrderEvent EventOf(DocumentDto order, string state, string? reason) => new()
    {
        OrderId = order.Id,
        Number = order.Number,
        State = state,
        SupplierId = order.ContactId,
        SupplierNumber = order.Contact?.Number,
        SupplierName = order.Contact?.Name,
        OrderDate = order.DocumentDate,
        ExpectedDate = PurchaseReader.Day(order.Fields, PurchasingDocuments.ExpectedDate),
        Currency = order.Currency,
        Net = order.Totals.Net,
        Tax = order.Totals.Tax,
        Gross = order.Totals.Gross,
        Reason = reason,
        Lines =
        [
            .. order.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => new PurchaseOrderEventLine
            {
                OrderLineId = l.Id,
                ItemId = l.ItemId,
                ItemNumber = l.ItemNumber,
                SupplierSku = PurchaseReader.TextOf(l.Fields, PurchasingDocuments.SupplierSku),
                Name = l.Name,
                Quantity = l.Quantity,
                Unit = l.Unit,
                UnitPrice = l.UnitPrice,
                DiscountPercent = l.DiscountPercent,
                Amount = l.Amount,
            }),
        ],
    };
}

/// <summary>The rules of orders and goods receipts beyond those of the core.</summary>
internal sealed class PurchasingValidator(PurchasingContext context) : IDocumentValidator
{
    /// <summary>Nothing is ordered from the supplier at the moment.</summary>
    public const string SupplierBlocked = "supplier_blocked";

    /// <summary>A line without a price whose item has no condition at the supplier.</summary>
    public const string PriceRequired = "price_required";

    /// <summary>The condition of the item is in another currency than the order: a note that stops nothing.</summary>
    public const string OtherCurrency = "condition_other_currency";

    /// <summary>Less than the supplier delivers: a note that stops nothing.</summary>
    public const string BelowMinQuantity = "below_min_quantity";

    /// <summary>A quantity that cannot be ordered or received.</summary>
    public const string QuantityInvalid = "quantity_invalid";

    /// <summary>The goods are expected before they are ordered.</summary>
    public const string ExpectedBeforeDate = "expected_before_date";

    /// <summary>A text of a field is too long.</summary>
    public const string FieldTooLong = "field_too_long";

    /// <summary>Orders and goods receipts have no counter documents.</summary>
    public const string CounterNotSupported = "counter_not_supported";

    /// <summary>A goods receipt is made from more than one order.</summary>
    public const string OneOrder = "receipt_one_order";

    /// <summary>No line of the goods receipt has a quantity.</summary>
    public const string NothingReceived = "receipt_empty";

    /// <summary>The location is none of the company or out of use.</summary>
    public const string LocationUnknown = "unknown_location";

    /// <summary>The goods are said to come later than today.</summary>
    public const string DateInFuture = "date_in_future";

    /// <summary>The most characters of a field.</summary>
    public const int FieldLength = 300;

    public async Task ValidateAsync(DocumentValidationContext validation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(validation);
        if (validation.Type.Id is not (PurchasingDocuments.Order or PurchasingDocuments.Receipt))
        {
            return;
        }

        var document = validation.Document;
        if (document.Kind != DocumentKind.Regular)
        {
            // an order is cancelled and a goods receipt taken back; thrown, not added: not even a draft of a counter document is kept
            throw new BizException(CounterNotSupported, "purchasing.Error.Counter");
        }

        foreach (var (key, _) in document.Fields.Where(f => f.Value.ValueKind == JsonValueKind.String && f.Value.GetString()!.Length > FieldLength))
        {
            validation.Add(FieldTooLong, "purchasing.Problem.TextTooLong", "Fields." + key, args: FieldLength);
        }

        await (validation.Type.Id == PurchasingDocuments.Order ? OrderAsync(validation, ct) : ReceiptAsync(validation, ct));
    }

    private async Task OrderAsync(DocumentValidationContext validation, CancellationToken ct)
    {
        var document = validation.Document;
        if (PurchaseReader.Day(document.Fields, PurchasingDocuments.ExpectedDate) is { } expected && expected < document.DocumentDate)
        {
            validation.Add(ExpectedBeforeDate, "purchasing.Problem.ExpectedBeforeDate", "Fields." + PurchasingDocuments.ExpectedDate);
        }

        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        foreach (var line in items.Where(l => l.Quantity <= 0m))
        {
            validation.Add(QuantityInvalid, "purchasing.Error.MinQuantity", nameof(DocumentLineInput.Quantity), line.Id);
        }

        var conditions = new Dictionary<Guid, (decimal MinQuantity, string Currency)>();
        if (document.ContactId is { } supplier)
        {
            var db = context.Db;
            var blocked = db.SupplierProfile.Where(p => p.SupplierId == supplier && p.IsBlocked).Select(p => p.BlockReason);
            if (await blocked.ToListAsync(ct) is [var reason])
            {
                // it stops the placing; the draft stays, and orders that were placed go on
                validation.Add(SupplierBlocked, "purchasing.Problem.SupplierBlocked", nameof(DocumentInput.ContactId), args: reason ?? string.Empty);
            }

            var wanted = items.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
            var found = db.SupplierCondition.Where(c => c.SupplierId == supplier && wanted.Contains(c.ItemId)).Select(c => new { c.ItemId, c.MinQuantity, c.Currency });
            conditions = (await found.ToListAsync(ct)).ToDictionary(c => c.ItemId, c => (c.MinQuantity, c.Currency));
        }

        foreach (var line in items)
        {
            var known = line.ItemId is { } item && conditions.TryGetValue(item, out var condition) ? condition : default;
            if (known.Currency is { } other && other != document.Currency)
            {
                // MatBiz knows no rate: the price is typed, or the order takes the currency of the condition
                var name = TextCatalog.Find("places.Currency." + other, context.Actor.Language) ?? other;
                if (line.UnitPrice == 0m)
                {
                    validation.Add(PriceRequired, "purchasing.Problem.PriceRequired.Currency", nameof(DocumentLineInput.UnitPrice), line.Id, args: name);
                }
                else
                {
                    validation.Add(OtherCurrency, "purchasing.Problem.OtherCurrency", nameof(DocumentLineInput.UnitPrice), line.Id, blocking: false, args: name);
                }
            }
            else if (line.UnitPrice == 0m && known.Currency is null)
            {
                validation.Add(PriceRequired, "purchasing.Problem.PriceRequired", nameof(DocumentLineInput.UnitPrice), line.Id);
            }

            if (line.Quantity > 0m && line.Quantity < known.MinQuantity)
            {
                validation.Add(BelowMinQuantity, "purchasing.Problem.MinQuantity", nameof(DocumentLineInput.Quantity), line.Id, blocking: false, args: Text(known.MinQuantity));
            }
        }
    }

    private async Task ReceiptAsync(DocumentValidationContext validation, CancellationToken ct)
    {
        var document = validation.Document;
        if ((await validation.SourcesAsync(ct)).Count > 1)
        {
            validation.Add(OneOrder, "purchasing.Problem.OneOrder");
        }

        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        foreach (var line in items.Where(l => l.Quantity < 0m))
        {
            validation.Add(QuantityInvalid, "purchasing.Problem.Negative", nameof(DocumentLineInput.Quantity), line.Id);
        }

        if (items.Count > 0 && items.All(l => l.Quantity == 0m))
        {
            validation.Add(NothingReceived, "purchasing.Problem.NothingReceived", nameof(DocumentInput.Lines));
        }

        if (document.SupplyDate is { } day && day > await context.TodayAsync(ct))
        {
            validation.Add(DateInFuture, "purchasing.Problem.FutureDate", nameof(DocumentInput.SupplyDate));
        }

        // without the module stock nobody asks for a location; one that was chosen before stays
        if (PurchaseReader.TextOf(document.Fields, PurchasingDocuments.Location) is { } chosen && context.Stock is { Available: true } stock
            && (!Guid.TryParse(chosen, out var location) || (await stock.LocationsAsync(ct)).All(l => l.Id != location || !l.IsActive)))
        {
            validation.Add(LocationUnknown, "purchasing.Problem.LocationUnknown", "Fields." + PurchasingDocuments.Location);
        }
    }

    private string Text(decimal quantity) =>
        quantity.ToString("#,0.###", System.Globalization.CultureInfo.GetCultureInfo(context.Actor.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-GB" : "de-DE"));
}
