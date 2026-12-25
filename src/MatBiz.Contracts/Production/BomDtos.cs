namespace MatBiz.Contracts.Production;

/// <summary>What an article is made of (E-08): one bill of materials for each article.</summary>
public sealed record BomDto
{
    /// <summary>The article; the bill is found by it.</summary>
    public required Guid ItemId { get; init; }

    public long Revision { get; init; }

    public string ItemNumber { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    /// <summary>The label of the unit of the article.</summary>
    public string Unit { get; init; } = string.Empty;

    public string? Notes { get; init; }

    /// <summary>How many components it has; the list has no <see cref="Lines"/>.</summary>
    public int Components { get; init; }

    /// <summary>Whether the article was deleted or is no goods any more: nothing can be made of the bill, only deleting it is left.</summary>
    public bool IsGone { get; init; }

    /// <summary>The components, for one piece of the article.</summary>
    public IReadOnlyList<BomLineDto> Lines { get; init; } = [];

    /// <summary>What a piece costs now by its components; null when the cost of one is not known, in the list, and for whoever may not see purchase prices.</summary>
    public decimal? UnitCost { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>A component of a bill of materials.</summary>
public sealed record BomLineDto
{
    public required Guid ComponentId { get; init; }

    public string ComponentNumber { get; init; } = string.Empty;

    public string ComponentName { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    /// <summary>How much one piece of the article needs.</summary>
    public decimal Quantity { get; init; }

    /// <summary>Whether the component has a bill itself: it is made with an order of its own.</summary>
    public bool HasBom { get; init; }

    /// <summary>What a unit costs now; null when nobody knows, and for whoever may not see purchase prices.</summary>
    public decimal? UnitCost { get; init; }
}

/// <summary>A bill of materials as it is saved, all of it.</summary>
public sealed record BomInput
{
    public string? Notes { get; init; }

    public IReadOnlyList<BomLineInput> Lines { get; init; } = [];
}

/// <summary>A component of <see cref="BomInput"/>.</summary>
/// <param name="ComponentId">The article.</param>
/// <param name="Quantity">How much one piece needs: more than 0, at most 1,000,000.</param>
public sealed record BomLineInput(Guid ComponentId, decimal Quantity);

/// <summary>An article a component goes into.</summary>
public sealed record BomUseDto(Guid ItemId, string ItemNumber, string ItemName, string Unit, decimal Quantity);
