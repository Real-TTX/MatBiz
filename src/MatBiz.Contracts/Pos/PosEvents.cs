using MatBiz.Domain.Pos;

namespace MatBiz.Contracts.Pos;

/// <summary>The names of the module <c>pos</c> (E-10) others speak about.</summary>
public static class PosNames
{
    /// <summary>The document type of a till receipt, and the kind of record of a sale: both have the same id.</summary>
    public const string Receipt = "pos.receipt";

    /// <summary>The kind of record of a till.</summary>
    public const string Register = "pos.register";

    /// <summary>The kind of record of a shift.</summary>
    public const string Shift = "pos.shift";
}

/// <summary>The rights of the module.</summary>
public static class PosRights
{
    /// <summary>Selling at a till and opening its shift.</summary>
    public const string Sell = "pos.sell";

    /// <summary>Cancelling a sale (with <see cref="Sell"/>: the counter receipt is issued at a till).</summary>
    public const string Cancel = "pos.cancel";

    /// <summary>Putting cash in, taking it out and closing a shift.</summary>
    public const string Close = "pos.close";

    /// <summary>Seeing sales, shifts and their reports.</summary>
    public const string Read = "pos.read";

    /// <summary>Setting up tills and their quick keys.</summary>
    public const string Manage = "pos.manage";
}

/// <summary>The events of the module.</summary>
public static class PosEvents
{
    /// <summary>A sale was completed: its receipt is issued (<see cref="PosSaleEvent"/>).</summary>
    public const string SaleCompleted = "pos.sale.completed";

    /// <summary>A sale was cancelled: its counter receipt is issued (<see cref="PosSaleEvent"/> of the cancellation).</summary>
    public const string SaleCancelled = "pos.sale.cancelled";

    /// <summary>A shift was closed (<see cref="PosShiftEvent"/>).</summary>
    public const string ShiftClosed = "pos.shift.closed";
}

/// <summary>What the events of a sale carry.</summary>
public sealed record PosSaleEvent
{
    /// <summary>The sale, and its receipt among the documents.</summary>
    public required Guid Id { get; init; }

    /// <summary>The number of the receipt.</summary>
    public required string Number { get; init; }

    public TillSaleKind Kind { get; init; }

    /// <summary>The sale a cancellation takes back; null for a sale.</summary>
    public Guid? OriginalId { get; init; }

    /// <summary>The number of that sale.</summary>
    public string? OriginalNumber { get; init; }

    public required Guid RegisterId { get; init; }

    public string RegisterName { get; init; } = string.Empty;

    public required Guid ShiftId { get; init; }

    public Guid? ContactId { get; init; }

    /// <summary>What was paid; negative for a cancellation.</summary>
    public decimal Total { get; init; }

    public string Currency { get; init; } = string.Empty;

    /// <summary>When (UTC).</summary>
    public DateTime FinishedAt { get; init; }

    /// <summary>Whether the receipt says that it is only practice (no signature where the law asks for one).</summary>
    public bool IsTraining { get; init; }
}

/// <summary>What the event of a closed shift carries.</summary>
public sealed record PosShiftEvent
{
    public required Guid Id { get; init; }

    public required Guid RegisterId { get; init; }

    public string RegisterName { get; init; } = string.Empty;

    /// <summary>The number of the closing at its till, without gaps from 1.</summary>
    public long ClosingNumber { get; init; }

    /// <summary>What was sold, less what was cancelled.</summary>
    public decimal Total { get; init; }

    public decimal ExpectedCash { get; init; }

    public decimal CountedCash { get; init; }

    public decimal Difference { get; init; }

    public string Currency { get; init; } = string.Empty;

    /// <summary>When (UTC).</summary>
    public DateTime ClosedAt { get; init; }
}
