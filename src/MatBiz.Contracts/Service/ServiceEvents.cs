using MatBiz.Domain.Service;

namespace MatBiz.Contracts.Service;

/// <summary>The events of the module service, all of version 1.</summary>
public static class ServiceEvents
{
    /// <summary>A service order was made (<see cref="ServiceOrderEvent"/>).</summary>
    public const string Created = "service.order.created";

    /// <summary>A service order was changed in any way that has no event of its own (<see cref="ServiceOrderEvent"/>).</summary>
    public const string Updated = "service.order.updated";

    /// <summary>The work of a service order is done (<see cref="ServiceOrderEvent"/>, with its items, hours and amount).</summary>
    public const string Completed = "service.order.completed";

    /// <summary>A service order became the draft of an invoice (<see cref="ServiceOrderEvent"/>, with <see cref="ServiceOrderEvent.InvoiceId"/>).</summary>
    public const string Billed = "service.order.billed";
}

/// <summary>The names other modules and clients use.</summary>
public static class ServiceNames
{
    /// <summary>The kind of record of a service order; also the reference of its movements in the stock.</summary>
    public const string OrderRecord = "service.order";

    /// <summary>The kind of record of an installation.</summary>
    public const string AssetRecord = "service.asset";
}

/// <summary>A service order as it is after what happened.</summary>
public sealed record ServiceOrderEvent
{
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    /// <summary>The title of the order, as a notification shows it.</summary>
    public required string Name { get; init; }

    public ServiceOrderKind Kind { get; init; }

    public ServicePriority Priority { get; init; }

    public ServiceOrderStatus Status { get; init; }

    public Guid? ContactId { get; init; }

    public string? ContactName { get; init; }

    public Guid? AssetId { get; init; }

    public long? TechnicianId { get; init; }

    public DateOnly? ScheduledDate { get; init; }

    public DateOnly? DoneDate { get; init; }

    public decimal Hours { get; init; }

    /// <summary>What the items come to without tax; null while the price of one is not known.</summary>
    public decimal? Amount { get; init; }

    public required string Currency { get; init; }

    public Guid? InvoiceId { get; init; }

    public IReadOnlyList<ServiceOrderEventItem> Items { get; init; } = [];
}

/// <summary>Hours or material of a <see cref="ServiceOrderEvent"/>.</summary>
/// <param name="Id">The item.</param>
/// <param name="Kind">Hours or material.</param>
/// <param name="Description">What was done or used.</param>
/// <param name="Quantity">The hours, or how much.</param>
/// <param name="UnitPrice">The price of one without tax; null while nobody knows it.</param>
/// <param name="ItemId">The article of the module items; null for none.</param>
public sealed record ServiceOrderEventItem(Guid Id, ServiceItemKind Kind, string? Description, decimal Quantity, decimal? UnitPrice, Guid? ItemId);
