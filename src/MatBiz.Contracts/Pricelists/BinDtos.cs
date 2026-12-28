namespace MatBiz.Contracts.Pricelists;

/// <summary>A storage bin: a place in a location where goods lie. It has no stock of its own.</summary>
public sealed record BinDto
{
    public required Guid Id { get; init; }

    /// <summary>The location (its id in the module stock).</summary>
    public required Guid LocationId { get; init; }

    public string? LocationName { get; init; }

    /// <summary>Its short name (<c>A-03-2</c>), unique in the location.</summary>
    public required string Code { get; init; }

    public string? Name { get; init; }

    /// <summary>Whether items can still get it.</summary>
    public bool IsActive { get; init; }

    /// <summary>How many items lie there.</summary>
    public int Items { get; init; }

    public long Revision { get; init; }
}

/// <summary>A storage bin to create or change (<c>POST bins</c>).</summary>
public sealed record BinInput
{
    /// <summary>The bin to change, or the id the client chose for a new one; null for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The location; a stored bin keeps it.</summary>
    public Guid LocationId { get; init; }

    /// <summary>At most 30 characters.</summary>
    public string? Code { get; init; }

    public string? Name { get; init; }

    /// <summary>Whether items can get it; null for yes.</summary>
    public bool? IsActive { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }
}

/// <summary>Where an item lies in a location.</summary>
public sealed record ItemBinDto
{
    public required Guid ItemId { get; init; }

    public required Guid LocationId { get; init; }

    public string? LocationName { get; init; }

    /// <summary>The bin; null while the item has none there.</summary>
    public Guid? BinId { get; init; }

    public string? BinCode { get; init; }

    public string? BinName { get; init; }

    /// <summary>The revision to send back with a change; 0 while the item never had a bin there.</summary>
    public long Revision { get; init; }
}

/// <summary>Puts an item into a bin (<c>PUT items/{itemId}/bins/{locationId}</c>).</summary>
public sealed record ItemBinInput
{
    /// <summary>The bin; null takes the item out of its bin.</summary>
    public Guid? BinId { get; init; }

    /// <summary>The revision the client saw, 0 for an item without a bin; null does not check.</summary>
    public long? Revision { get; init; }
}
