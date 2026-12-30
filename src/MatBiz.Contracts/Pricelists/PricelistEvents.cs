namespace MatBiz.Contracts.Pricelists;

/// <summary>The events of the module <c>pricelists</c>, all of version 1. None names a price.</summary>
public static class PricelistEvents
{
    /// <summary>A price list, its prices or its assignments changed, or it is gone (<see cref="PriceListChangedEvent"/>).</summary>
    public const string ListChanged = "pricelists.list.changed";

    /// <summary>The credit limit or the delivery block of a customer changed (<see cref="CreditChangedEvent"/>).</summary>
    public const string CreditChanged = "pricelists.credit.changed";

    /// <summary>An order over the credit limit, or of a blocked customer, was confirmed: once for each order (<see cref="CreditExceededEvent"/>).</summary>
    public const string CreditExceeded = "pricelists.credit.exceeded";
}

/// <summary>What <see cref="PricelistEvents.ListChanged"/> says.</summary>
public sealed record PriceListChangedEvent
{
    /// <summary>The list.</summary>
    public required Guid PriceListId { get; init; }

    public string Code { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>Whether the list is gone.</summary>
    public bool Deleted { get; init; }
}

/// <summary>What <see cref="PricelistEvents.CreditChanged"/> says.</summary>
public sealed record CreditChangedEvent
{
    /// <summary>The customer.</summary>
    public required Guid ContactId { get; init; }

    /// <summary>Its own limit in the currency of the company; null when it has none of its own.</summary>
    public decimal? CreditLimit { get; init; }

    /// <summary>Whether it has no limit at all, whatever the setting says.</summary>
    public bool IsUnlimited { get; init; }

    /// <summary>Whether nothing is delivered to it.</summary>
    public bool IsBlocked { get; init; }
}

/// <summary>What <see cref="PricelistEvents.CreditExceeded"/> says.</summary>
public sealed record CreditExceededEvent
{
    /// <summary>The order.</summary>
    public required Guid OrderId { get; init; }

    public string? OrderNumber { get; init; }

    /// <summary>The delivery note of the order that was issued for a blocked customer; null when it is about the confirmation of the order.</summary>
    public Guid? DeliveryId { get; init; }

    public string? DeliveryNumber { get; init; }

    /// <summary>The customer.</summary>
    public required Guid ContactId { get; init; }

    public string? ContactName { get; init; }

    /// <summary>The currency of the company, of the amounts below.</summary>
    public required string Currency { get; init; }

    /// <summary>The limit; null when there is none and the delivery block is the reason.</summary>
    public decimal? CreditLimit { get; init; }

    /// <summary>What was known to be open with the order; null when only the block was looked at.</summary>
    public decimal? Used { get; init; }

    /// <summary>Whether the customer is blocked.</summary>
    public bool IsBlocked { get; init; }

    /// <summary>Whether it was refused but for the right to override it; false when it was only a hint.</summary>
    public bool Overridden { get; init; }
}
