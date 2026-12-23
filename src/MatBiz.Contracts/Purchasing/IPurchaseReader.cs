namespace MatBiz.Contracts.Purchasing;

/// <summary>
/// The read contract of the module <c>purchasing</c> (ARCHITECTURE 4.3): what is on its way, and where an item is bought. While the module is off
/// (or not installed) the kernel's empty implementation answers: <see cref="Available"/> is false and nothing is found. It works in the company of the
/// actor. What is on its way asks for no right of the module, but names an order only to whoever may read orders; a price is only there for them too.
/// </summary>
public interface IPurchaseReader
{
    /// <summary>Whether the module is on in the company: without it, the caller hides what needs purchasing.</summary>
    bool Available { get; }

    /// <summary>What is ordered of <paramref name="itemIds"/> (null: of every item) and has not come yet, and what drafts have; items without either are left out.</summary>
    Task<IReadOnlyList<OnOrderDto>> OnOrderAsync(IReadOnlyCollection<Guid>? itemIds = null, CancellationToken ct = default);

    /// <summary>The preferred condition of an item; null when no supplier has it, and for whoever may not read purchase prices of the module.</summary>
    Task<SupplierConditionDto?> PreferredSourceAsync(Guid itemId, CancellationToken ct = default);

    /// <summary>
    /// What should be ordered now, for the page of the stock; null without the module stock and for whoever may not read purchase prices of the module.
    /// Orders are made of it on the page of the module.
    /// </summary>
    Task<ReorderProposalDto?> ProposalAsync(CancellationToken ct = default);

    /// <summary>What the company knows of a supplier; null when nothing was saved. The system and whoever may write or read orders gets it.</summary>
    Task<SupplierProfileDto?> SupplierAsync(Guid supplierId, CancellationToken ct = default);
}

/// <summary>What is on its way of an item.</summary>
public sealed record OnOrderDto
{
    public required Guid ItemId { get; init; }

    /// <summary>What placed orders still expect.</summary>
    public decimal Ordered { get; init; }

    /// <summary>What drafts of orders have.</summary>
    public decimal Drafted { get; init; }

    /// <summary>The orders, those expected first before; empty for whoever may not read orders.</summary>
    public IReadOnlyList<OnOrderSourceDto> Orders { get; init; } = [];
}

/// <summary>An order that brings goods.</summary>
/// <param name="OrderId">The order.</param>
/// <param name="Number">Its number; null for a draft.</param>
/// <param name="Quantity">What is still to come of the item.</param>
/// <param name="ExpectedDate">The day the goods are expected; null for none.</param>
public sealed record OnOrderSourceDto(Guid OrderId, string? Number, decimal Quantity, DateOnly? ExpectedDate);
