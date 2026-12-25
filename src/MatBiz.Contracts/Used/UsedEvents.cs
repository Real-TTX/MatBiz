namespace MatBiz.Contracts.Used;

/// <summary>The events of the module <c>used</c>, all of version 1. None names a purchase price or a margin: an event leaves MatBiz through webhooks.</summary>
public static class UsedEvents
{
    /// <summary>A purchase voucher was issued (<see cref="UsedVoucherEvent"/>).</summary>
    public const string VoucherIssued = "used.voucher.issued";

    /// <summary>A single piece was sold with an invoice (<see cref="UsedItemSoldEvent"/>).</summary>
    public const string ItemSold = "used.item.sold";
}

/// <summary>What <see cref="UsedEvents.VoucherIssued"/> says.</summary>
public sealed record UsedVoucherEvent
{
    /// <summary>The voucher.</summary>
    public required Guid VoucherId { get; init; }

    public string? Number { get; init; }

    /// <summary>The day of the purchase.</summary>
    public DateOnly Date { get; init; }

    /// <summary>The seller; null when the voucher only has a name.</summary>
    public Guid? ContactAppId { get; init; }

    /// <summary>The items that were bought.</summary>
    public IReadOnlyList<Guid> Items { get; init; } = [];
}

/// <summary>What <see cref="UsedEvents.ItemSold"/> says.</summary>
public sealed record UsedItemSoldEvent
{
    /// <summary>The item.</summary>
    public required Guid ItemAppId { get; init; }

    public string? ItemNumber { get; init; }

    public string? Name { get; init; }

    /// <summary>The invoice.</summary>
    public required Guid InvoiceAppId { get; init; }

    public string? InvoiceNumber { get; init; }

    public DateOnly Date { get; init; }
}
