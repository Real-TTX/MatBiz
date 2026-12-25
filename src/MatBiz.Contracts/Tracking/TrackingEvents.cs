namespace MatBiz.Contracts.Tracking;

/// <summary>The events of the module tracking, all of version 1.</summary>
public static class TrackingEvents
{
    /// <summary>A batch came to be (<see cref="TrackingNumberEvent"/>).</summary>
    public const string BatchCreated = "tracking.batch.created";

    /// <summary>A batch was blocked (<see cref="TrackingNumberEvent"/>).</summary>
    public const string BatchBlocked = "tracking.batch.blocked";

    /// <summary>A batch in stock reaches its best before date soon, once for each batch (<see cref="TrackingNumberEvent"/>).</summary>
    public const string BatchExpiring = "tracking.batch.expiring";

    /// <summary>A serial number came in for the first time (<see cref="TrackingNumberEvent"/>).</summary>
    public const string SerialRegistered = "tracking.serial.registered";
}

/// <summary>The payload of every event of the module.</summary>
public sealed record TrackingNumberEvent
{
    /// <summary>The batch or the serial number.</summary>
    public required Guid Id { get; init; }

    /// <summary>What a notification says: the number, the item and what matters of it.</summary>
    public required string Name { get; init; }

    public required string Number { get; init; }

    public required Guid ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    public DateOnly? BestBefore { get; init; }

    /// <summary>Why a batch was blocked.</summary>
    public string? Reason { get; init; }
}

/// <summary>The names other modules and clients use.</summary>
public static class TrackingNames
{
    /// <summary>The kind of record of a batch.</summary>
    public const string BatchRecord = "tracking.batch";

    /// <summary>The kind of record of a serial number.</summary>
    public const string SerialRecord = "tracking.serial";

    /// <summary>
    /// The key of the numbers at a line of a document or of a booking (K-13): <c>serials</c> with a number in each line (or an array), or <c>batch1</c>,
    /// <c>quantity1</c>, <c>bestBefore1</c>, <c>batch2</c> … (or an array <c>batches</c> of <c>number</c>, <c>quantity</c>, <c>bestBefore</c>).
    /// </summary>
    public const string Numbers = "tracking.numbers";
}

/// <summary>The rights of the module.</summary>
public static class TrackingRights
{
    /// <summary>Seeing batches, serial numbers and where they went.</summary>
    public const string Read = "tracking.read";

    /// <summary>Choosing how an item is tracked, assigning numbers, changing batches.</summary>
    public const string Write = "tracking.write";

    /// <summary>Blocking and releasing a batch.</summary>
    public const string Block = "tracking.block";
}
