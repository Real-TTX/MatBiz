using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;

namespace MatBiz.Sales.Business;

/// <summary>
/// What follows from a transition of a quote or an order: its event in the outbox, in the transaction of the change. A confirmed order something
/// was already made from is not cancelled.
/// </summary>
public sealed class SalesHandler(IDocuments documents) : IDocumentTypeHandler
{
    /// <summary>The order was delivered or billed already.</summary>
    public const string HasSuccessors = "has_successors";

    public async Task OnTransitionAsync(DocumentTransitionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var action = context.Transition.Action;
        if (context.Type.Id == SalesDocuments.Order && action == OrderActions.Cancel && await HasSuccessorsAsync(context.Document.Id, ct))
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

    /// <summary>Whether an issued document that still counts was made from the order. A draft is none: it cannot be issued any more once the order is cancelled.</summary>
    private async Task<bool> HasSuccessorsAsync(Guid order, CancellationToken ct) =>
        (await documents.ChainAsync(order, ct)).Successors.Any(s => s.Phase == DocumentPhase.Issued);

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
