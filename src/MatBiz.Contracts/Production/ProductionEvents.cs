namespace MatBiz.Contracts.Production;

/// <summary>The events of the module production, all of version 1 with <see cref="ProductionOrderEvent"/>.</summary>
public static class ProductionEvents
{
    /// <summary>An order was made.</summary>
    public const string Created = "production.order.created";

    /// <summary>An order was changed: its quantity, its days, its components or what they really take.</summary>
    public const string Updated = "production.order.updated";

    /// <summary>Somebody works on an order.</summary>
    public const string Started = "production.order.started";

    /// <summary>A part of an order is done; the order goes on.</summary>
    public const string Produced = "production.order.produced";

    /// <summary>An order is done; with what was made last, if anything.</summary>
    public const string Completed = "production.order.completed";

    /// <summary>Something that was made was taken back; the order is open again.</summary>
    public const string Reversed = "production.order.reversed";

    /// <summary>An order was given up.</summary>
    public const string Cancelled = "production.order.cancelled";
}

/// <summary>The names other modules and clients use.</summary>
public static class ProductionNames
{
    /// <summary>The kind of record of an order; the stock names it in its journal.</summary>
    public const string OrderRecord = "production.order";

    /// <summary>The kind of record of a bill of materials.</summary>
    public const string BomRecord = "production.bom";
}

/// <summary>An order as it is after what happened. It says no cost: whoever hears it need not have the right to see one.</summary>
public sealed record ProductionOrderEvent
{
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public required Guid ItemId { get; init; }

    public string ItemNumber { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    /// <summary>How much was ordered.</summary>
    public decimal Quantity { get; init; }

    /// <summary>How much was made in all.</summary>
    public decimal CompletedQuantity { get; init; }

    public ProductionStatus Status { get; init; }

    public DateOnly? DueDate { get; init; }

    /// <summary>What was reported or taken back with this event; null for any other.</summary>
    public Guid? OutputId { get; init; }

    /// <summary>How many pieces that were; 0 for any other event.</summary>
    public decimal OutputQuantity { get; init; }

    /// <summary>What it took of the components.</summary>
    public IReadOnlyList<ProductionConsumptionDto> Consumed { get; init; } = [];
}
