using MatBiz.Domain;

namespace MatBiz.Contracts.Pricelists;

/// <summary>A price list.</summary>
public sealed record PriceListDto
{
    public required Guid Id { get; init; }

    /// <summary>Its short name (<c>HAENDLER</c>), unique in the company.</summary>
    public required string Code { get; init; }

    public required string Name { get; init; }

    /// <summary>The currency of its prices; it applies only to documents in it.</summary>
    public required string Currency { get; init; }

    /// <summary>Whether its prices are net or gross.</summary>
    public PriceMode PriceMode { get; init; }

    /// <summary>The first day it applies; null since always.</summary>
    public DateOnly? ValidFrom { get; init; }

    /// <summary>The last day it applies; null for ever.</summary>
    public DateOnly? ValidTo { get; init; }

    public bool IsActive { get; init; }

    /// <summary>What it takes off the item's own price where it has no price, in percent; null for nothing.</summary>
    public decimal? DiscountPercent { get; init; }

    public string? Notes { get; init; }

    /// <summary>Whether it applies today: active and inside its period.</summary>
    public bool AppliesToday { get; init; }

    /// <summary>How many prices it has.</summary>
    public int Lines { get; init; }

    /// <summary>How many contacts and groups it is for.</summary>
    public int Assignments { get; init; }

    /// <summary>The revision to send back with a change.</summary>
    public long Revision { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>A price list to create or change (<c>POST lists</c>, <c>PUT lists/{id}</c>).</summary>
public sealed record PriceListInput
{
    /// <summary>The list; for a new one the id the client chose, or null.</summary>
    public Guid? Id { get; init; }

    /// <summary>Its short name, at most 30 characters.</summary>
    public string? Code { get; init; }

    public string? Name { get; init; }

    /// <summary>The currency; null for the one of the company. A list with prices keeps its currency.</summary>
    public string? Currency { get; init; }

    /// <summary>Net or gross; null for net. A list with prices keeps it.</summary>
    public PriceMode? PriceMode { get; init; }

    public DateOnly? ValidFrom { get; init; }

    /// <summary>Never before <see cref="ValidFrom"/>.</summary>
    public DateOnly? ValidTo { get; init; }

    /// <summary>Whether it is in use; null for yes.</summary>
    public bool? IsActive { get; init; }

    /// <summary>0 to 100; only for a list in the currency of the company.</summary>
    public decimal? DiscountPercent { get; init; }

    public string? Notes { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }
}

/// <summary>Makes a new list of an existing one with all its prices (<c>POST lists/{id}/copy</c>); whom it is for is not copied.</summary>
public sealed record PriceListCopyInput
{
    /// <summary>The id the client chose for the new list, or null.</summary>
    public Guid? Id { get; init; }

    public string? Code { get; init; }

    public string? Name { get; init; }

    /// <summary>The surcharge on every price in percent; below 0 a deduction (from -100 to 1000).</summary>
    public decimal? Percent { get; init; }

    /// <summary>The first day the new list applies.</summary>
    public DateOnly? ValidFrom { get; init; }

    /// <summary>The last day the new list applies.</summary>
    public DateOnly? ValidTo { get; init; }
}

/// <summary>A price of a list.</summary>
public sealed record PriceListLineDto
{
    public required Guid Id { get; init; }

    public required Guid PriceListId { get; init; }

    /// <summary>The short name of the list.</summary>
    public string PriceListCode { get; init; } = string.Empty;

    public string PriceListName { get; init; } = string.Empty;

    /// <summary>Whether its list applies today.</summary>
    public bool AppliesToday { get; init; }

    public required Guid ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    public string? Unit { get; init; }

    /// <summary>The quantity from which it applies.</summary>
    public decimal MinQuantity { get; init; }

    /// <summary>The price of one unit in currency and price mode of the list.</summary>
    public decimal Price { get; init; }

    public string Currency { get; init; } = "EUR";

    public PriceMode PriceMode { get; init; }

    public long Revision { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>A price to create or change (<c>POST lists/{id}/lines</c>).</summary>
public sealed record PriceListLineInput
{
    /// <summary>The price to change, or the id the client chose for a new one; null for a new one.</summary>
    public Guid? Id { get; init; }

    public Guid ItemId { get; init; }

    /// <summary>The quantity from which it applies, above 0; null for 1.</summary>
    public decimal? MinQuantity { get; init; }

    /// <summary>From 0, at most four places.</summary>
    public decimal? Price { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }
}

/// <summary>Whom a price list is for: a contact or a price group.</summary>
public sealed record PriceListAssignmentDto
{
    public required Guid Id { get; init; }

    public required Guid PriceListId { get; init; }

    /// <summary>The contact; null for a group.</summary>
    public Guid? ContactId { get; init; }

    public string? ContactNumber { get; init; }

    public string? ContactName { get; init; }

    /// <summary>The key of the price group (value list <c>contacts.group</c>); null for a contact.</summary>
    public string? PriceGroup { get; init; }

    public string? PriceGroupName { get; init; }

    /// <summary>The place among the lists of the same contact or group; the smallest comes first.</summary>
    public int Rank { get; init; }

    public long Revision { get; init; }
}

/// <summary>Assigns a price list (<c>POST lists/{id}/assignments</c>): to a contact or to a price group, exactly one of them.</summary>
public sealed record PriceListAssignmentInput
{
    /// <summary>The assignment to change, or the id the client chose for a new one; null for a new one.</summary>
    public Guid? Id { get; init; }

    public Guid? ContactId { get; init; }

    public string? PriceGroup { get; init; }

    /// <summary>1 to 999; null for 1.</summary>
    public int? Rank { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }
}

/// <summary>A price list as a contact has it.</summary>
/// <param name="List">The list.</param>
/// <param name="Assignment">Through what the contact has it.</param>
public sealed record ContactPriceListDto(PriceListDto List, PriceListAssignmentDto Assignment);

/// <summary>What a customer pays for an item (<c>GET quote</c>), as a new line of a document would have it.</summary>
public sealed record PriceQuoteDto
{
    public required Guid ContactId { get; init; }

    public required Guid ItemId { get; init; }

    public decimal Quantity { get; init; }

    public DateOnly Day { get; init; }

    public string Currency { get; init; } = "EUR";

    public PriceMode PriceMode { get; init; }

    /// <summary>The price of one unit; null when there is none.</summary>
    public decimal? Price { get; init; }

    /// <summary>Where it comes from: <see cref="PricelistNames.PriceSource"/>, or <c>items.item</c> for the item's own price; null without a price.</summary>
    public string? Source { get; init; }

    /// <summary>The source as a person reads it; null for the item's own price.</summary>
    public string? Label { get; init; }

    /// <summary>The price list; null for the item's own price.</summary>
    public Guid? PriceListId { get; init; }

    /// <summary>The item's own price for the quantity; null when it has none.</summary>
    public decimal? ItemPrice { get; init; }
}
