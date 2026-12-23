namespace MatBiz.Contracts.Sales;

/// <summary>
/// What <see cref="SalesEvents.DeliveryIssued"/> says (W-02): a delivery note as it was issued, with its item lines. It names no price, as the
/// paper does not.
/// </summary>
public sealed record DeliveryIssuedEvent
{
    /// <summary>The delivery note.</summary>
    public required Guid DeliveryId { get; init; }

    /// <summary>Its number.</summary>
    public string? Number { get; init; }

    /// <summary>The order it was made from.</summary>
    public required Guid OrderId { get; init; }

    public string? OrderNumber { get; init; }

    public string? ContactName { get; init; }

    /// <summary>The day the goods are delivered.</summary>
    public DateOnly? DeliveryDate { get; init; }

    /// <summary>The item lines in their order.</summary>
    public IReadOnlyList<DeliveryEventLine> Lines { get; init; } = [];
}

/// <summary>What <see cref="SalesEvents.DeliveryCancelled"/> says (W-02): the delivery note that was taken back, with the lines it had.</summary>
public sealed record DeliveryCancelledEvent
{
    /// <summary>The delivery note.</summary>
    public required Guid DeliveryId { get; init; }

    /// <summary>Its number.</summary>
    public string? Number { get; init; }

    /// <summary>The order it was made from.</summary>
    public required Guid OrderId { get; init; }

    public string? OrderNumber { get; init; }

    public string? ContactName { get; init; }

    /// <summary>The day the goods were delivered.</summary>
    public DateOnly? DeliveryDate { get; init; }

    /// <summary>Why it was cancelled.</summary>
    public string? Reason { get; init; }

    /// <summary>The item lines in their order.</summary>
    public IReadOnlyList<DeliveryEventLine> Lines { get; init; } = [];
}

/// <summary>An item line of a delivery note in an event.</summary>
public sealed record DeliveryEventLine
{
    /// <summary>The line of the order it delivers.</summary>
    public required Guid OrderLineId { get; init; }

    /// <summary>The item; null for a line written by hand.</summary>
    public Guid? ItemId { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }
}
