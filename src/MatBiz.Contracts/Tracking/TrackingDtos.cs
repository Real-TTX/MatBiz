using MatBiz.Contracts.Stock;

namespace MatBiz.Contracts.Tracking;

/// <summary>How an item is tracked.</summary>
public enum TrackingMode
{
    /// <summary>Only its quantity counts.</summary>
    None = 0,

    /// <summary>Every piece has a number of its own.</summary>
    Serial = 1,

    /// <summary>Goods made together share a number.</summary>
    Batch = 2,
}

/// <summary>Where a serial number is.</summary>
public enum SerialStatus
{
    InStock = 0,

    /// <summary>It left with a document.</summary>
    Out = 1,

    /// <summary>It was written off by hand or by a stocktake.</summary>
    Scrapped = 2,
}

/// <summary>What is known of the numbers of a movement of the stock.</summary>
public enum TrackingEntryState
{
    /// <summary>A number is named.</summary>
    Assigned = 0,

    /// <summary>Nobody named one yet.</summary>
    Open = 1,

    /// <summary>The number that was named cannot be: it lies somewhere else, or it left already.</summary>
    Conflict = 2,

    /// <summary>It never had a number and was taken back since.</summary>
    Offset = 3,
}

/// <summary>How an item is tracked (<c>GET /api/apps/v1/tracking/items/{itemId}</c>).</summary>
public sealed record TrackingSetupDto
{
    public required Guid ItemId { get; init; }

    /// <summary>What a change names; 0 while nobody set anything.</summary>
    public long Revision { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    public string? Unit { get; init; }

    public TrackingMode Mode { get; init; }

    /// <summary>Whether a new batch needs a best before date.</summary>
    public bool BestBeforeRequired { get; init; }

    /// <summary>How many days before the date people are told; null for the setting of the company.</summary>
    public int? WarnDays { get; init; }

    /// <summary>Whether the kind may change now: there is no stock and nothing is open.</summary>
    public bool CanChangeMode { get; init; }

    public decimal OnHand { get; init; }

    /// <summary>The movements that wait for numbers.</summary>
    public int Open { get; init; }
}

/// <summary>The setting alone, as <c>GET changes</c> names it (<c>tracking.setup</c>); what is there of the item comes with <c>stock.level</c>.</summary>
public sealed record TrackingSettingDto(Guid ItemId, long Revision, TrackingMode Mode, bool BestBeforeRequired, int? WarnDays);

/// <summary>How an item is to be tracked.</summary>
public sealed record TrackingSetupInput(TrackingMode Mode, bool BestBeforeRequired = false, int? WarnDays = null, long? Revision = null);

/// <summary>A batch.</summary>
public sealed record BatchDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public required Guid ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    public string? Unit { get; init; }

    public required string Number { get; init; }

    public DateOnly? BestBefore { get; init; }

    public DateOnly? ProducedOn { get; init; }

    /// <summary>The number the supplier gave it, when it is another one.</summary>
    public string? SupplierBatch { get; init; }

    public string? Note { get; init; }

    public bool IsBlocked { get; init; }

    public string? BlockReason { get; init; }

    /// <summary>What is there over every location.</summary>
    public decimal OnHand { get; init; }

    /// <summary>What is there at each location, without those with nothing.</summary>
    public IReadOnlyList<BatchLevelDto> Levels { get; init; } = [];

    /// <summary>The best before date is over.</summary>
    public bool IsExpired { get; init; }

    /// <summary>The best before date comes within the days of warning, or is over.</summary>
    public bool IsExpiring { get; init; }

    /// <summary>The days until the best before date; below zero once it is over.</summary>
    public int? DaysLeft { get; init; }
}

/// <summary>What is there of a batch at a location.</summary>
public sealed record BatchLevelDto(Guid LocationId, string? LocationName, decimal Quantity);

/// <summary>A batch to make (without <see cref="Id"/>, or with one that is free) or to change.</summary>
public sealed record BatchInput
{
    public Guid? Id { get; init; }

    /// <summary>The item; only for a new one.</summary>
    public Guid? ItemId { get; init; }

    public string? Number { get; init; }

    public DateOnly? BestBefore { get; init; }

    public DateOnly? ProducedOn { get; init; }

    public string? SupplierBatch { get; init; }

    public string? Note { get; init; }

    public long? Revision { get; init; }
}

/// <summary>Why a batch is blocked.</summary>
public sealed record BatchBlockInput(string? Reason, long? Revision = null);

/// <summary>A serial number.</summary>
public sealed record SerialDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public required Guid ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    public required string Number { get; init; }

    public SerialStatus Status { get; init; }

    /// <summary>Where it lies; null once it left.</summary>
    public Guid? LocationId { get; init; }

    public string? LocationName { get; init; }

    public DateTime Created { get; init; }
}

/// <summary>The numbers of a movement.</summary>
public sealed record AssignmentInput
{
    /// <summary>The serial numbers.</summary>
    public IReadOnlyList<string> Serials { get; init; } = [];

    /// <summary>The batches with their parts.</summary>
    public IReadOnlyList<AssignmentPart> Batches { get; init; } = [];
}

/// <summary>A part of a batch.</summary>
/// <param name="Number">The number of the batch.</param>
/// <param name="Quantity">How much of it, without a sign.</param>
/// <param name="BestBefore">Its best before date; only for one that is new.</param>
public sealed record AssignmentPart(string Number, decimal Quantity, DateOnly? BestBefore = null);

/// <summary>Which numbers to take for a quantity: what expires first, first.</summary>
public sealed record AssignmentSuggestionDto
{
    public required Guid ItemId { get; init; }

    public TrackingMode Mode { get; init; }

    public decimal Quantity { get; init; }

    /// <summary>The batches to take from.</summary>
    public IReadOnlyList<AssignmentPart> Batches { get; init; } = [];

    /// <summary>The serial numbers to take, the longest in stock first.</summary>
    public IReadOnlyList<string> Serials { get; init; } = [];

    /// <summary>What no number covers.</summary>
    public decimal Missing { get; init; }
}

/// <summary>A movement of the stock that waits for its numbers.</summary>
public sealed record OpenAssignmentDto
{
    /// <summary>The movement; a transfer is named by the one that takes out and stands for both.</summary>
    public required Guid MovementId { get; init; }

    public required Guid ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    public string? Unit { get; init; }

    public TrackingMode Mode { get; init; }

    public bool BestBeforeRequired { get; init; }

    public StockMovementKind Kind { get; init; }

    /// <summary>What came in (positive) or went out (negative) and has no number yet.</summary>
    public decimal Quantity { get; init; }

    public DateOnly MovementDate { get; init; }

    public Guid LocationId { get; init; }

    public string? LocationName { get; init; }

    /// <summary>Where a transfer goes.</summary>
    public string? TargetLocationName { get; init; }

    /// <summary>The kind of document; null for a movement without one, or one the reader may not see.</summary>
    public string? DocumentType { get; init; }

    public Guid? DocumentId { get; init; }

    public string? DocumentNumber { get; init; }

    public string? ContactName { get; init; }

    /// <summary>Whether numbers were named that cannot be.</summary>
    public bool IsConflict { get; init; }

    /// <summary>The numbers that were named.</summary>
    public IReadOnlyList<string> Wanted { get; init; } = [];

    /// <summary>Why they cannot be, in the language of the reader.</summary>
    public string? Reason { get; init; }
}

/// <summary>Where a batch or a serial number came from and where it went.</summary>
public sealed record TraceDto
{
    public TrackingMode Mode { get; init; }

    /// <summary>The batch or the serial number.</summary>
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public required Guid ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    public string? Unit { get; init; }

    /// <summary>What came in, oldest first.</summary>
    public IReadOnlyList<TraceStepDto> Received { get; init; } = [];

    /// <summary>What went out, oldest first.</summary>
    public IReadOnlyList<TraceStepDto> Issued { get; init; } = [];

    /// <summary>The way from one location to another, each as what came in there.</summary>
    public IReadOnlyList<TraceStepDto> Moved { get; init; } = [];

    /// <summary>Whether documents stand behind it whose numbers the reader may not see.</summary>
    public bool HasHidden { get; init; }

    /// <summary>The movements of the item nobody named numbers for: any of them may have moved this one, so the way is not certain to be whole.</summary>
    public int Open { get; init; }
}

/// <summary>A step of a batch or a serial number.</summary>
public sealed record TraceStepDto
{
    public DateOnly Date { get; init; }

    /// <summary>How much, without a sign.</summary>
    public decimal Quantity { get; init; }

    public StockMovementKind Kind { get; init; }

    public string? LocationName { get; init; }

    /// <summary>The kind of document; null for none, or one the reader may not see.</summary>
    public string? DocumentType { get; init; }

    public Guid? DocumentId { get; init; }

    public string? DocumentNumber { get; init; }

    /// <summary>The supplier or the customer.</summary>
    public Guid? ContactId { get; init; }

    public string? ContactName { get; init; }

    /// <summary>How much of it was taken back since (a cancelled delivery note or goods receipt).</summary>
    public decimal Returned { get; init; }

    /// <summary>It takes another step back.</summary>
    public bool IsReturn { get; init; }
}
