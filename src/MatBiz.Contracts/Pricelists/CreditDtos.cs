namespace MatBiz.Contracts.Pricelists;

/// <summary>What is open in another currency than the company's; it is not part of the sum.</summary>
/// <param name="Currency">The currency.</param>
/// <param name="OpenItems">The open items; null when they are not known.</param>
/// <param name="OpenOrders">The confirmed orders not billed yet; null when they are not known.</param>
public sealed record CreditCurrencyDto(string Currency, decimal? OpenItems, decimal? OpenOrders);

/// <summary>The credit of a customer: limit, block and what stands against it now, in the currency of the company.</summary>
public sealed record CreditStateDto
{
    public required Guid ContactId { get; init; }

    public string? ContactNumber { get; init; }

    public string? ContactName { get; init; }

    /// <summary>The currency of the company.</summary>
    public required string Currency { get; init; }

    /// <summary>The limit that applies: its own, else the one of the settings; null for none.</summary>
    public decimal? Limit { get; init; }

    /// <summary>The customer's own limit; null when it has none of its own.</summary>
    public decimal? CreditLimit { get; init; }

    /// <summary>Whether it has no limit, whatever the settings say.</summary>
    public bool IsUnlimited { get; init; }

    /// <summary>Whether nothing is delivered to it.</summary>
    public bool IsBlocked { get; init; }

    public string? BlockReason { get; init; }

    public string? Notes { get; init; }

    /// <summary>The open items, less credits; null when they are not known (the module payments is off).</summary>
    public decimal? OpenItems { get; init; }

    /// <summary>The confirmed orders not billed yet; null when they are not known (the module sales is off).</summary>
    public decimal? OpenOrders { get; init; }

    /// <summary>What is known to stand against the limit; only complete with <see cref="IsComplete"/>.</summary>
    public decimal Used { get; init; }

    /// <summary>What is left of the limit, below 0 when it is exceeded; null without a limit.</summary>
    public decimal? Free { get; init; }

    /// <summary>Whether <see cref="Used"/> is more than the limit.</summary>
    public bool IsOver { get; init; }

    /// <summary>Whether <see cref="Used"/> is everything: false when a part is not known or in another currency.</summary>
    public bool IsComplete { get; init; }

    /// <summary>What is open in other currencies.</summary>
    public IReadOnlyList<CreditCurrencyDto> OtherCurrencies { get; init; } = [];

    /// <summary>The revision to send back with a change; 0 while nothing was saved for the customer.</summary>
    public long Revision { get; init; }
}

/// <summary>The credit limit and the delivery block of a customer (<c>PUT credit/{contactId}</c>).</summary>
public sealed record CreditInput
{
    /// <summary>The customer's own limit in the currency of the company, from 0; null for the one of the settings.</summary>
    public decimal? CreditLimit { get; init; }

    /// <summary>No limit, whatever the settings say; then <see cref="CreditLimit"/> is null.</summary>
    public bool IsUnlimited { get; init; }

    public bool IsBlocked { get; init; }

    /// <summary>Why nothing is delivered; needed for a block.</summary>
    public string? BlockReason { get; init; }

    public string? Notes { get; init; }

    /// <summary>The revision the client saw, 0 for a customer without one; null does not check.</summary>
    public long? Revision { get; init; }
}
