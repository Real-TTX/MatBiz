using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;

namespace MatBiz.Sales.Business;

/// <summary>
/// What follows from a transition of a quote, an order or a delivery note: its event in the outbox, in the transaction of the change. A confirmed order
/// something was already made from is not cancelled, nor a delivery note while something of it is billed. A delivery note moves its order to partly delivered, delivered or back (W-02).
/// </summary>
public sealed class SalesHandler(IDocuments documents) : IDocumentTypeHandler
{
    /// <summary>The order was delivered or billed already.</summary>
    public const string HasSuccessors = "has_successors";

    public async Task OnTransitionAsync(DocumentTransitionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var action = context.Transition.Action;
        if (context.Type.Id == SalesDocuments.Delivery)
        {
            await DeliveryAsync(context, ct);
            return;
        }

        // a draft made from the order is none: it cannot be issued any more once the order is cancelled
        if (context.Type.Id == SalesDocuments.Order && action == OrderActions.Cancel && await documents.HasSuccessorsAsync(context.Document.Id, ct))
        {
            throw new BizException(HasSuccessors, "sales.Error.HasSuccessors");
        }

        var name = (context.Type.Id, action) switch
        {
            (SalesDocuments.Quote, QuoteActions.Send) => SalesEvents.QuoteSent,
            (SalesDocuments.Quote, QuoteActions.Accept) => SalesEvents.QuoteAccepted,
            (SalesDocuments.Quote, QuoteActions.Reject) => SalesEvents.QuoteRejected,
            (SalesDocuments.Order, OrderActions.Confirm) => SalesEvents.OrderConfirmed,
            (SalesDocuments.Order, OrderActions.Complete) => SalesEvents.OrderCompleted,
            (SalesDocuments.Order, OrderActions.Cancel) => SalesEvents.OrderCancelled,
            _ => null,
        };
        if (name is not null)
        {
            context.Publish(name, EventOf(context.Document, context.Sources, context.Reason));
        }
    }

    private async Task DeliveryAsync(DocumentTransitionContext context, CancellationToken ct)
    {
        var document = context.Document;
        var cancelled = context.Transition.Action == DeliveryActions.Cancel;
        if (cancelled && await documents.IsTakenAsync(document.Id, ct))
        {
            // what is billed is billed: the credit note over all of it first, then the goods come back
            throw new BizException(HasSuccessors, "sales.Error.DeliveryInvoiced");
        }

        var order = await context.SourceAsync(context.Sources is [var one] ? one : throw new InvalidOperationException($"The delivery note {document.Id} has no order."), ct);

        // a completed order stays completed when a draft that was left over goes out; a delivery that is taken back opens it again, for it is to be delivered anew
        if (order.Phase == DocumentPhase.Issued && (cancelled || order.State != OrderStates.Completed))
        {
            await context.MoveSourceAsync(order.Id, StateOf(order.Lines), ct);
        }

        IReadOnlyList<DeliveryEventLine> lines =
        [
            .. document.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.SourceLineId is not null)
                .Select(l => new DeliveryEventLine { OrderLineId = l.SourceLineId!.Value, ItemId = l.ItemId, Quantity = l.Quantity, Unit = l.Unit }),
        ];
        if (cancelled)
        {
            context.Publish(SalesEvents.DeliveryCancelled, new DeliveryCancelledEvent
            {
                DeliveryId = document.Id,
                Number = document.Number,
                OrderId = order.Id,
                OrderNumber = order.Number,
                ContactName = document.Contact?.Name,
                DeliveryDate = document.SupplyDate,
                Reason = context.Reason,
                Lines = lines,
            });
        }
        else
        {
            context.Publish(SalesEvents.DeliveryIssued, new DeliveryIssuedEvent
            {
                DeliveryId = document.Id,
                Number = document.Number,
                OrderId = order.Id,
                OrderNumber = order.Number,
                ContactName = document.Contact?.Name,
                DeliveryDate = document.SupplyDate,
                Lines = lines,
            });
        }
    }

    /// <summary>The state of an order by what is delivered of its lines: nothing, a part, or all of every line.</summary>
    internal static string StateOf(IReadOnlyList<DocumentSourceLine> lines) =>
        lines.All(l => l.Taken == 0m) ? OrderStates.Confirmed
        : lines.All(l => l.Quantity >= 0m ? l.Taken >= l.Quantity : l.Taken <= l.Quantity) ? OrderStates.Delivered
        : OrderStates.PartlyDelivered;

    internal static SalesDocumentEvent EventOf(DocumentDto document, IReadOnlyList<Guid> sources, string? reason) => new()
    {
        AppId = document.Id,
        TypeId = document.TypeId,
        Number = document.Number,
        State = document.State,
        ContactAppId = document.ContactId,
        ContactNumber = document.Contact?.Number,
        ContactName = document.Contact?.Name,
        DocumentDate = document.DocumentDate,
        DeliveryDate = DeliveryDateOf(document),
        Reference = document.Reference,
        Currency = document.Currency,
        PriceMode = document.PriceMode,
        Net = document.Totals.Net,
        Tax = document.Totals.Tax,
        Gross = document.Totals.Gross,
        SourceAppId = sources.Count == 0 ? null : sources[0],
        Reason = reason,
        Lines =
        [
            .. document.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => new SalesDocumentEventLine
            {
                LineAppId = l.Id,
                Position = l.Position,
                ItemAppId = l.ItemId,
                ItemNumber = l.ItemNumber,
                Name = l.Name,
                Quantity = l.Quantity,
                Unit = l.Unit,
                UnitPrice = l.UnitPrice,
                DiscountPercent = l.DiscountPercent,
                TaxCase = l.TaxCase,
                TaxPercent = l.TaxPercent,
                Amount = l.Amount,
            }),
        ],
    };

    /// <summary>The day the customer wants the order; null for none.</summary>
    internal static DateOnly? DeliveryDateOf(DocumentDto document) =>
        document.Fields.TryGetValue(SalesDocuments.DeliveryDate, out var value) && value.ValueKind == JsonValueKind.String
        && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;
}
