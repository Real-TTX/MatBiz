namespace MatBiz.Contracts.Purchasing;

/// <summary>What an item costs at a supplier (W-03): at most one condition for each pair, exactly one of an item is the preferred one.</summary>
public sealed record SupplierConditionDto
{
    public required Guid Id { get; init; }

    /// <summary>The supplier (a contact).</summary>
    public required Guid SupplierId { get; init; }

    public string? SupplierNumber { get; init; }

    public string? SupplierName { get; init; }

    public required Guid ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    /// <summary>The label of the unit the item is counted in.</summary>
    public string? Unit { get; init; }

    /// <summary>The number the supplier has for the item.</summary>
    public string? SupplierSku { get; init; }

    /// <summary>The net price of one unit in <see cref="Currency"/>, four places.</summary>
    public decimal Price { get; init; }

    /// <summary>The currency of the price (ISO 4217).</summary>
    public string Currency { get; init; } = string.Empty;

    /// <summary>The least quantity the supplier delivers.</summary>
    public decimal MinQuantity { get; init; }

    /// <summary>How many days the goods take.</summary>
    public int LeadTimeDays { get; init; }

    /// <summary>Whether the item is bought here when nobody says otherwise.</summary>
    public bool IsPreferred { get; init; }

    /// <summary>Whether nothing is ordered from the supplier at the moment.</summary>
    public bool SupplierBlocked { get; init; }

    public long Revision { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>A condition to create or change (<c>POST conditions</c>, <c>PUT conditions/{id}</c>).</summary>
public sealed record SupplierConditionInput
{
    /// <summary>The condition; for a new one the id the client chose, or null.</summary>
    public Guid? Id { get; init; }

    public Guid SupplierId { get; init; }

    public Guid ItemId { get; init; }

    public string? SupplierSku { get; init; }

    /// <summary>The net price of one unit, from 0.</summary>
    public decimal? Price { get; init; }

    /// <summary>The currency of the price; null for the one of the company.</summary>
    public string? Currency { get; init; }

    /// <summary>The least quantity, above 0; null for 1.</summary>
    public decimal? MinQuantity { get; init; }

    /// <summary>The days the goods take, 0 to 365; null for 0.</summary>
    public int? LeadTimeDays { get; init; }

    /// <summary>True makes it the preferred one, in place of the one before; the first one of an item always is.</summary>
    public bool? IsPreferred { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }
}

/// <summary>What the company knows of a supplier beyond the contact.</summary>
public sealed record SupplierProfileDto
{
    /// <summary>The supplier (a contact).</summary>
    public required Guid SupplierId { get; init; }

    /// <summary>Our customer number there.</summary>
    public string? CustomerAccount { get; init; }

    /// <summary>The days we have to pay; null for the usual term of the company.</summary>
    public int? PaymentTermDays { get; init; }

    /// <summary>Whether nothing is ordered there at the moment. Orders that were placed stay.</summary>
    public bool IsBlocked { get; init; }

    public string? BlockReason { get; init; }

    /// <summary>0 while nothing was saved yet.</summary>
    public long Revision { get; init; }
}

/// <summary>A supplier profile to save (<c>PUT suppliers/{id}</c>).</summary>
public sealed record SupplierProfileInput
{
    public string? CustomerAccount { get; init; }

    /// <summary>0 to 3650; null for the usual term of the company.</summary>
    public int? PaymentTermDays { get; init; }

    public bool IsBlocked { get; init; }

    /// <summary>Why nothing is ordered there; kept only while <see cref="IsBlocked"/>.</summary>
    public string? BlockReason { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }
}

/// <summary>What a delete of a record of the module carries.</summary>
/// <param name="Revision">The revision the client saw; null does not check.</param>
public sealed record PurchasingRevisionInput(long? Revision = null);
