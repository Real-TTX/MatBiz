using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;

namespace MatBiz.Contracts.Purchasing;

/// <summary>A goods receipt (W-03). It has no prices: who books it sees what came, not what it costs.</summary>
public sealed record ReceiptDto
{
    public required Guid Id { get; init; }

    /// <summary>The number (<c>WE-2026-0031</c>), taken when it is booked; null for a draft.</summary>
    public string? Number { get; init; }

    /// <summary>The state (<see cref="ReceiptStates"/>).</summary>
    public required string State { get; init; }

    /// <summary>The name of the state in the language of the one who acts.</summary>
    public string? StateLabel { get; init; }

    /// <summary>Why it was taken back.</summary>
    public string? StateReason { get; init; }

    public DocumentPhase Phase { get; init; }

    /// <summary>The day the goods came; null for a draft that takes the day it is booked.</summary>
    public DateOnly? ReceiptDate { get; init; }

    /// <summary>The order the goods came for.</summary>
    public Guid? OrderId { get; init; }

    public string? OrderNumber { get; init; }

    public Guid? SupplierId { get; init; }

    public string? SupplierNumber { get; init; }

    public string? SupplierName { get; init; }

    /// <summary>The number on the supplier's delivery note.</summary>
    public string? DeliveryNote { get; init; }

    /// <summary>The location the goods go to; null for the default one of the stock.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The name of <see cref="LocationId"/>; null without the module stock.</summary>
    public string? LocationName { get; init; }

    public IReadOnlyList<ReceiptLineDto> Lines { get; init; } = [];

    /// <summary>What has to be put right before a draft can be booked.</summary>
    public IReadOnlyList<DocumentProblemDto> Problems { get; init; } = [];

    /// <summary>What the one who acts may do with it now.</summary>
    public IReadOnlyList<DocumentActionDto> Actions { get; init; } = [];

    /// <summary>When it was booked (UTC).</summary>
    public DateTime? BookedAt { get; init; }

    public long Revision { get; init; }

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>A line of a goods receipt.</summary>
public sealed record ReceiptLineDto
{
    public required Guid Id { get; init; }

    public int Position { get; init; }

    public DocumentLineKind Kind { get; init; }

    /// <summary>The line of the order it came for.</summary>
    public Guid? OrderLineId { get; init; }

    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string Name { get; init; } = string.Empty;

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }
}

/// <summary>What came of an order (<c>POST orders/{id}/receipts</c>): booked in one call.</summary>
public sealed record ReceiptInput
{
    /// <summary>The id the goods receipt gets; null to let the server choose. Sent twice, it is booked once.</summary>
    public Guid? Id { get; init; }

    /// <summary>The day the goods came; null for today.</summary>
    public DateOnly? ReceiptDate { get; init; }

    /// <summary>The number on the supplier's delivery note.</summary>
    public string? DeliveryNote { get; init; }

    /// <summary>The location the goods go to; null for the default one.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>What came of which line, 0 for nothing; null or empty for everything that is open.</summary>
    public IReadOnlyList<ReceiptLineInput>? Lines { get; init; }
}

/// <summary>What came of one line of an order.</summary>
/// <param name="OrderLineId">The line of the order.</param>
/// <param name="Quantity">How much came.</param>
public sealed record ReceiptLineInput(Guid OrderLineId, decimal Quantity);

/// <summary>Why a goods receipt is taken back (<c>POST receipts/{id}/reverse</c>).</summary>
/// <param name="Reason">The reason, required.</param>
/// <param name="Revision">The revision the client saw; null does not check.</param>
public sealed record ReceiptReverseInput(string? Reason, long? Revision = null);

/// <summary>What is ordered, received and open of a line of an order; no price.</summary>
public sealed record OpenLineDto
{
    public required Guid OrderLineId { get; init; }

    public int Position { get; init; }

    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    /// <summary>The number the supplier has for the item.</summary>
    public string? SupplierSku { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Unit { get; init; }

    public decimal Ordered { get; init; }

    /// <summary>What booked goods receipts have.</summary>
    public decimal Received { get; init; }

    /// <summary>What drafts of goods receipts have.</summary>
    public decimal Drafted { get; init; }

    /// <summary>What a further goods receipt can take; 0 for a cancelled order.</summary>
    public decimal Open { get; init; }
}

/// <summary>An order whose goods are expected, as whoever books them in sees it: no price.</summary>
public sealed record ExpectedOrderDto
{
    public required Guid OrderId { get; init; }

    public string? Number { get; init; }

    public Guid? SupplierId { get; init; }

    public string? SupplierName { get; init; }

    public DateOnly OrderDate { get; init; }

    /// <summary>The state of the order (<see cref="PurchaseOrderStates"/>).</summary>
    public required string State { get; init; }

    /// <summary>The name of the state in the language of the one who acts.</summary>
    public string? StateLabel { get; init; }

    /// <summary>The day the goods are expected; null when nobody said one.</summary>
    public DateOnly? ExpectedDate { get; init; }

    /// <summary>Whether <see cref="ExpectedDate"/> is over.</summary>
    public bool IsLate { get; init; }

    /// <summary>What is ordered, received and open of every item line.</summary>
    public IReadOnlyList<OpenLineDto> Lines { get; init; } = [];
}
