using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;

namespace MatBiz.Contracts.Sales;

/// <summary>A delivery note (W-02). It has no prices: who reads it sees what was delivered, not what it costs.</summary>
public sealed record DeliveryDto
{
    public required Guid Id { get; init; }

    /// <summary>The number (<c>LS-2026-0204</c>); null for a draft whose number is taken at the issue.</summary>
    public string? Number { get; init; }

    /// <summary>The state (<see cref="DeliveryStates"/>).</summary>
    public required string State { get; init; }

    /// <summary>The name of the state in the language of the one who acts.</summary>
    public string? StateLabel { get; init; }

    /// <summary>Why it was cancelled.</summary>
    public string? StateReason { get; init; }

    public DocumentPhase Phase { get; init; }

    public DateOnly DocumentDate { get; init; }

    /// <summary>The day the goods are delivered; the issue fills a missing one with the date of the document.</summary>
    public DateOnly? DeliveryDate { get; init; }

    /// <summary>The order it was made from; null for whoever may not read orders.</summary>
    public Guid? OrderId { get; init; }

    /// <summary>The number of that order; null for whoever may not read orders (the paper for the customer names it).</summary>
    public string? OrderNumber { get; init; }

    public Guid? ContactId { get; init; }

    public string? ContactNumber { get; init; }

    public string? ContactName { get; init; }

    /// <summary>Where the goods go; null: to the billing address.</summary>
    public DocumentAddressDto? ShippingAddress { get; init; }

    /// <summary>The way it goes ("Paket", "Spedition").</summary>
    public string? ShippingMethod { get; init; }

    /// <summary>The number of the parcel.</summary>
    public string? TrackingNumber { get; init; }

    /// <summary>The number of packages.</summary>
    public decimal? Packages { get; init; }

    /// <summary>The weight in kilograms.</summary>
    public decimal? Weight { get; init; }

    /// <summary>The reference of the customer.</summary>
    public string? Reference { get; init; }

    public string? Subject { get; init; }

    public string? IntroText { get; init; }

    public string? ClosingText { get; init; }

    /// <summary>The language of the paper.</summary>
    public string? Language { get; init; }

    public IReadOnlyList<DeliveryLineDto> Lines { get; init; } = [];

    /// <summary>What is still wrong with it, for the one who acts.</summary>
    public IReadOnlyList<DocumentProblemDto> Problems { get; init; } = [];

    /// <summary>The actions the one who acts may take now.</summary>
    public IReadOnlyList<DocumentActionDto> Actions { get; init; } = [];

    public DateTime? IssuedAt { get; init; }

    public long Revision { get; init; }

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>A line of a delivery note.</summary>
public sealed record DeliveryLineDto
{
    public required Guid Id { get; init; }

    /// <summary>The place of the line, from 1.</summary>
    public int Position { get; init; }

    /// <summary>An item or a line of text.</summary>
    public DocumentLineKind Kind { get; init; }

    /// <summary>The line of the order it delivers; null for a line of text, and for whoever may not read orders.</summary>
    public Guid? OrderLineId { get; init; }

    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }
}

/// <summary>What <c>POST orders/{id}/deliveries</c> takes: nothing for everything that is open, or lines of the order with their quantities.</summary>
/// <param name="Lines">The lines of the order and how much of each; null or empty for everything still open.</param>
/// <param name="Id">The id the delivery note gets, chosen by the client: asked twice with the same id, the first one is answered again.</param>
public sealed record OrderToDeliveryInput(IReadOnlyList<SuccessorLineInput>? Lines = null, Guid? Id = null);

/// <summary>What a client sends to change a draft: the whole head (what is missing is cleared) and, when given, the lines.</summary>
public sealed record DeliveryInput
{
    /// <summary>The date of the document; null keeps it.</summary>
    public DateOnly? DocumentDate { get; init; }

    /// <summary>The day the goods are delivered.</summary>
    public DateOnly? DeliveryDate { get; init; }

    /// <summary>Where the goods go; null keeps the address.</summary>
    public DocumentAddressDto? ShippingAddress { get; init; }

    public string? ShippingMethod { get; init; }

    public string? TrackingNumber { get; init; }

    public decimal? Packages { get; init; }

    public decimal? Weight { get; init; }

    public string? Reference { get; init; }

    public string? Subject { get; init; }

    public string? IntroText { get; init; }

    public string? ClosingText { get; init; }

    /// <summary>The language of the paper; null keeps it.</summary>
    public string? Language { get; init; }

    /// <summary>The lines in their order; one that is missing is taken off. Null keeps the lines as they are.</summary>
    public IReadOnlyList<DeliveryLineInput>? Lines { get; init; }

    /// <summary>The revision the client saw; <c>If-Match</c> says the same.</summary>
    public long? Revision { get; init; }
}

/// <summary>A line in a <see cref="DeliveryInput"/>.</summary>
/// <param name="Id">The line of the delivery note; null for a new line of text.</param>
/// <param name="Quantity">How much of it is delivered, at most what is open on the order. A line of text has none.</param>
/// <param name="Name">Its text; null keeps it.</param>
/// <param name="Description">A longer text under it; null keeps it, an empty one clears it.</param>
public sealed record DeliveryLineInput(Guid? Id, decimal? Quantity = null, string? Name = null, string? Description = null);

/// <summary>How much of a line of an order is delivered and still open (W-02).</summary>
public sealed record OpenQuantityDto
{
    /// <summary>The line of the order.</summary>
    public required Guid OrderLineId { get; init; }

    /// <summary>The place of the line on the order, from 1.</summary>
    public int Position { get; init; }

    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public required string Name { get; init; }

    public string? Unit { get; init; }

    public decimal Ordered { get; init; }

    /// <summary>On issued delivery notes.</summary>
    public decimal Delivered { get; init; }

    /// <summary>On drafts of delivery notes.</summary>
    public decimal Drafted { get; init; }

    /// <summary>What may still be delivered: ordered less delivered less drafted.</summary>
    public decimal Open { get; init; }
}
