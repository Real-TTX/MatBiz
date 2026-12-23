using MatBiz.Domain;

namespace MatBiz.Contracts.Sales;

/// <summary>The events of the module sales, all of version 1 with <see cref="SalesDocumentEvent"/>.</summary>
public static class SalesEvents
{
    /// <summary>A quote went to the customer.</summary>
    public const string QuoteSent = "sales.quote.sent";

    /// <summary>The customer accepted a quote.</summary>
    public const string QuoteAccepted = "sales.quote.accepted";

    /// <summary>The customer rejected a quote.</summary>
    public const string QuoteRejected = "sales.quote.rejected";

    /// <summary>An order was confirmed: goods may be reserved for it.</summary>
    public const string OrderConfirmed = "sales.order.confirmed";

    /// <summary>An order is done.</summary>
    public const string OrderCompleted = "sales.order.completed";

    /// <summary>An order was given up, before or after it was confirmed.</summary>
    public const string OrderCancelled = "sales.order.cancelled";
}

/// <summary>
/// What every event of a quote or an order says (V-06): the document after the transition with its item lines. Lines of text are left out, and so
/// is everything only some people may see (purchase prices, margin): an event leaves MatBiz through webhooks.
/// </summary>
public sealed record SalesDocumentEvent
{
    /// <summary>The document.</summary>
    public required Guid AppId { get; init; }

    /// <summary><see cref="SalesDocuments.Quote"/> or <see cref="SalesDocuments.Order"/>.</summary>
    public required string TypeId { get; init; }

    /// <summary>Its number.</summary>
    public string? Number { get; init; }

    /// <summary>Its state after the transition (<see cref="QuoteStates"/>, <see cref="OrderStates"/>).</summary>
    public required string State { get; init; }

    /// <summary>The contact; null for a document written without one.</summary>
    public Guid? ContactAppId { get; init; }

    public string? ContactNumber { get; init; }

    public string? ContactName { get; init; }

    public DateOnly DocumentDate { get; init; }

    /// <summary>The day the customer wants the order; null for none and for a quote.</summary>
    public DateOnly? DeliveryDate { get; init; }

    /// <summary>The reference of the customer.</summary>
    public string? Reference { get; init; }

    public required string Currency { get; init; }

    /// <summary>Whether the prices of the lines are net or gross.</summary>
    public PriceMode PriceMode { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    /// <summary>The quote the order was made from; null for none and for a quote.</summary>
    public Guid? SourceAppId { get; init; }

    /// <summary>The reason given with the transition.</summary>
    public string? Reason { get; init; }

    /// <summary>The item lines in their order.</summary>
    public IReadOnlyList<SalesDocumentEventLine> Lines { get; init; } = [];
}

/// <summary>An item line in a <see cref="SalesDocumentEvent"/>.</summary>
public sealed record SalesDocumentEventLine
{
    /// <summary>The line; the lines of a document made from this one name it as their source.</summary>
    public required Guid LineAppId { get; init; }

    /// <summary>Its place on the document, from 1 (lines of text count too).</summary>
    public int Position { get; init; }

    /// <summary>The item; null for a line written by hand.</summary>
    public Guid? ItemAppId { get; init; }

    public string? ItemNumber { get; init; }

    public string? Name { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    public decimal UnitPrice { get; init; }

    public decimal DiscountPercent { get; init; }

    public string? TaxCase { get; init; }

    public decimal TaxPercent { get; init; }

    /// <summary>Quantity times price less the discount of the line, in the price mode of the document.</summary>
    public decimal Amount { get; init; }
}

/// <summary>What <c>POST quotes/{appId}/order</c> takes: nothing for everything that is open, or lines of the quote with their quantities.</summary>
/// <param name="Lines">The lines of the quote and how much of each; null or empty for everything still open.</param>
/// <param name="Id">The id the order gets, chosen by the client: asked twice with the same id, the first order is answered again.</param>
public sealed record QuoteToOrderInput(IReadOnlyList<Documents.SuccessorLineInput>? Lines = null, Guid? Id = null);
