using System.Text.Json;

namespace MatBiz.Contracts.Production;

/// <summary>Where an order of the production stands.</summary>
public enum ProductionStatus
{
    /// <summary>Made, not begun: everything can still be changed.</summary>
    Planned = 0,

    /// <summary>Somebody works on it: the actual quantities can be changed, and what is done is reported.</summary>
    Started = 1,

    /// <summary>Done.</summary>
    Completed = 2,

    /// <summary>Given up, with a reason; nothing was made.</summary>
    Cancelled = 3,
}

/// <summary>An order to make an article from its components.</summary>
public sealed record ProductionOrderDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public required string Number { get; init; }

    public required Guid ItemId { get; init; }

    public string ItemNumber { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    /// <summary>How much was ordered.</summary>
    public decimal Quantity { get; init; }

    /// <summary>How much was made.</summary>
    public decimal CompletedQuantity { get; init; }

    public ProductionStatus Status { get; init; }

    public DateOnly? PlannedStart { get; init; }

    public DateOnly? DueDate { get; init; }

    public DateOnly? CompletedDate { get; init; }

    /// <summary>Whether it is open and its day is over.</summary>
    public bool IsOverdue { get; init; }

    /// <summary>What a piece cost, over everything that was made; null when nobody knows, in the list, and for whoever may not see purchase prices.</summary>
    public decimal? UnitCost { get; init; }

    public string? Notes { get; init; }

    public string? CancelReason { get; init; }

    /// <summary>Whether the bill of materials was changed since: a planned order can take it anew.</summary>
    public bool BomChanged { get; init; }

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }

    /// <summary>The components; empty in the list.</summary>
    public IReadOnlyList<OrderComponentDto> Components { get; init; } = [];

    /// <summary>What was reported as done, the oldest first; empty in the list.</summary>
    public IReadOnlyList<ProductionOutputDto> Outputs { get; init; } = [];
}

/// <summary>A component of an order: what it needs, what it took, what is there.</summary>
public sealed record OrderComponentDto
{
    public required Guid ComponentId { get; init; }

    public string ComponentNumber { get; init; } = string.Empty;

    public string ComponentName { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    /// <summary>What the bill says for the ordered quantity.</summary>
    public decimal Quantity { get; init; }

    /// <summary>What it really takes, over the whole order.</summary>
    public decimal ActualQuantity { get; init; }

    /// <summary>What was taken with what is done already.</summary>
    public decimal ConsumedQuantity { get; init; }

    /// <summary>What is in stock over every location; null for an article the stock keeps no count of.</summary>
    public decimal? OnHand { get; init; }

    /// <summary>What of it nobody else holds: this order may take it. Null like <see cref="OnHand"/>.</summary>
    public decimal? Available { get; init; }

    /// <summary>Whether what is still needed is more than what is available.</summary>
    public bool IsShort { get; init; }

    /// <summary>Whether the component has a bill of materials itself.</summary>
    public bool HasBom { get; init; }
}

/// <summary>Pieces of an order that were reported as done, or what was used up without one.</summary>
public sealed record ProductionOutputDto
{
    public required Guid Id { get; init; }

    /// <summary>How many pieces; 0 when the order ended and the rest of its components was used up.</summary>
    public decimal Quantity { get; init; }

    public DateOnly Date { get; init; }

    /// <summary>Whether it ended the order.</summary>
    public bool IsFinal { get; init; }

    /// <summary>
    /// What a piece cost by its components when it was booked, and without a piece what was used up altogether; null when nobody knows, and for whoever may not see
    /// purchase prices.
    /// </summary>
    public decimal? UnitCost { get; init; }

    /// <summary>Whether the stock books it (the setting <c>production.bookStock</c> when it was reported).</summary>
    public bool BooksStock { get; init; }

    /// <summary>Whether the stock has it by now, also that it was taken back.</summary>
    public bool IsBooked { get; init; }

    /// <summary>The day it was taken back; null while it stands.</summary>
    public DateOnly? ReversedDate { get; init; }

    public string? ReverseReason { get; init; }

    /// <summary>The serial numbers or batches of what was made, in words; null for none.</summary>
    public string? Numbers { get; init; }

    /// <summary>What it took of each component.</summary>
    public IReadOnlyList<ProductionConsumptionDto> Consumed { get; init; } = [];
}

/// <summary>What was taken of a component.</summary>
public sealed record ProductionConsumptionDto(Guid ItemId, string ItemNumber, string ItemName, string Unit, decimal Quantity)
{
    /// <summary>The serial numbers or batches that were taken, in words; null for none, and in an event.</summary>
    public string? Numbers { get; init; }
}

/// <summary>A new order, or the changes of a planned one.</summary>
public sealed record ProductionOrderInput
{
    /// <summary>The id of a new order; the same one twice makes one order. Null for any.</summary>
    public Guid? Id { get; init; }

    /// <summary>The article; it needs a bill of materials and stays with the order.</summary>
    public Guid? ItemId { get; init; }

    public decimal? Quantity { get; init; }

    public DateOnly? PlannedStart { get; init; }

    /// <summary>When it has to be done; not before the start.</summary>
    public DateOnly? DueDate { get; init; }

    public string? Notes { get; init; }
}

/// <summary>What an order really takes of a component.</summary>
/// <param name="Quantity">Over the whole order; not less than what was taken already.</param>
public sealed record ActualQuantityInput(decimal? Quantity);

/// <summary>Pieces that are done.</summary>
public sealed record CompleteInput
{
    /// <summary>The id of the report: the same one twice is one. Null for any.</summary>
    public Guid? RequestId { get; init; }

    /// <summary>
    /// How many; null for what is still open. More than that takes more of the components, as much for each piece. 0 with <see cref="IsFinal"/> ends the order without another
    /// piece: what is left of its components was used up.
    /// </summary>
    public decimal? Quantity { get; init; }

    /// <summary>
    /// Whether the order is done with it: everything the components still have is taken. False takes the share of the components and leaves the order open, unless
    /// everything that was ordered is made.
    /// </summary>
    public bool IsFinal { get; init; } = true;

    /// <summary>The serial numbers or batches of what was made, by the id of the extension of the line (<c>tracking.numbers</c>).</summary>
    public IReadOnlyDictionary<string, JsonElement> Extensions { get; init; } = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

    /// <summary>The numbers of the components that have some.</summary>
    public IReadOnlyList<CompleteComponentInput> Components { get; init; } = [];
}

/// <summary>The serial numbers or batches taken of a component.</summary>
/// <param name="ComponentId">The article.</param>
/// <param name="Extensions">By the id of the extension of the line.</param>
public sealed record CompleteComponentInput(Guid ComponentId, IReadOnlyDictionary<string, JsonElement> Extensions);

/// <summary>Why an order is given up, or what was made is taken back.</summary>
public sealed record ProductionReasonInput(string? Reason);

/// <summary>How many orders are open.</summary>
/// <param name="Planned">Those nobody began.</param>
/// <param name="Started">Those somebody works on.</param>
/// <param name="Overdue">Those of both whose day is over.</param>
public sealed record ProductionSummaryDto(int Planned, int Started, int Overdue)
{
    /// <summary>All that are open.</summary>
    public int Open => Planned + Started;
}
