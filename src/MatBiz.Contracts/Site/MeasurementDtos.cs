using MatBiz.Domain.Site;

namespace MatBiz.Contracts.Site;

/// <summary>A sheet of measurements.</summary>
public sealed record MeasurementDto
{
    public required Guid Id { get; init; }

    /// <summary>The revision: give it back when changing, finishing or deleting.</summary>
    public long Revision { get; init; }

    public required Guid SiteId { get; init; }

    public required string SiteNumber { get; init; }

    public required string SiteName { get; init; }

    public required string Title { get; init; }

    /// <summary>The day it was measured: the day of supply of the invoice that bills it.</summary>
    public DateOnly MeasureDate { get; init; }

    /// <summary>Who measured.</summary>
    public long? PersonId { get; init; }

    public string? PersonName { get; init; }

    public MeasurementStatus Status { get; init; }

    /// <summary>Whether an invoice (or its draft) covers it; null without the right to read invoices.</summary>
    public bool? IsBilled { get; init; }

    public string? Notes { get; init; }

    public int LineCount { get; init; }

    /// <summary>The lines; only when one sheet is read.</summary>
    public IReadOnlyList<MeasurementLineDto> Lines { get; init; } = [];
}

/// <summary>A line of a sheet.</summary>
public sealed record MeasurementLineDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    /// <summary>The line of an order it measures; null for extra work.</summary>
    public Guid? OrderLineId { get; init; }

    /// <summary>What was measured: the name of the line of the order, or what somebody wrote for extra work.</summary>
    public required string Description { get; init; }

    /// <summary>The room or the part of the building.</summary>
    public string? Location { get; init; }

    /// <summary>The formula, <c>3 × 4,20 × 2,50</c>.</summary>
    public required string Formula { get; init; }

    /// <summary>What the formula comes to.</summary>
    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    /// <summary>The price of extra work, net or gross as the orders of the site are; null while nobody knows it, and without the right to read orders.</summary>
    public decimal? UnitPrice { get; init; }
}

/// <summary>What makes or changes the head of a sheet.</summary>
public sealed record MeasurementInput
{
    /// <summary>The id the client chose for a new sheet: sent twice, it makes one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision that was read; null does not check.</summary>
    public long? Revision { get; init; }

    /// <summary>The site of a new sheet; one that exists stays where it is.</summary>
    public Guid SiteId { get; init; }

    public string? Title { get; init; }

    /// <summary>The day it was measured, not after today; null for today.</summary>
    public DateOnly? MeasureDate { get; init; }

    /// <summary>Who measured; left out, the one who writes, and later who it was before.</summary>
    public long? PersonId { get; init; }

    public string? Notes { get; init; }
}

/// <summary>What makes or changes a line of a sheet.</summary>
public sealed record MeasurementLineInput
{
    /// <summary>The id the client chose for a new line: sent twice, it makes one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision of the line that was read; null does not check.</summary>
    public long? Revision { get; init; }

    /// <summary>The line of an order of the site; null for extra work.</summary>
    public Guid? OrderLineId { get; init; }

    /// <summary>What extra work it is; a line of an order has its own name.</summary>
    public string? Description { get; init; }

    public string? Location { get; init; }

    /// <summary>Numbers with + - × / and parentheses, <c>3 × 4,20 × 2,50</c>.</summary>
    public string? Formula { get; init; }

    /// <summary>The unit of extra work.</summary>
    public string? Unit { get; init; }

    /// <summary>The price of extra work, net or gross as the orders of the site are. Without the right to read orders it is ignored.</summary>
    public decimal? UnitPrice { get; init; }
}

/// <summary>Sets the price of extra work, also on a finished sheet: who measures need not know it.</summary>
/// <param name="UnitPrice">The price, net or gross as the orders of the site are; null while nobody knows it.</param>
/// <param name="Revision">The revision of the line that was read; null does not check.</param>
public sealed record MeasurementPriceInput(decimal? UnitPrice, long? Revision = null);
