namespace MatBiz.Contracts.Purchasing;

/// <summary>What should be ordered now (<c>GET reorder-proposal</c>).</summary>
public sealed record ReorderProposalDto
{
    /// <summary>The items below their reorder level that need goods, those with a supplier first, by supplier and number.</summary>
    public IReadOnlyList<ReorderLineDto> Lines { get; init; } = [];

    /// <summary>The items below their reorder level whose goods are on their way (or in a draft) already.</summary>
    public int Covered { get; init; }

    /// <summary>What <see cref="Lines"/> cost, net, for each currency.</summary>
    public IReadOnlyList<ReorderTotalDto> Totals { get; init; } = [];

    /// <summary>The suppliers of <see cref="Lines"/>.</summary>
    public int Suppliers { get; init; }
}

/// <summary>What a proposal costs in one currency.</summary>
/// <param name="Currency">The currency.</param>
/// <param name="Net">The net sum.</param>
public sealed record ReorderTotalDto(string Currency, decimal Net);

/// <summary>An item to order.</summary>
public sealed record ReorderLineDto
{
    public required Guid ItemId { get; init; }

    public string ItemNumber { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    /// <summary>What can still be promised of the stock.</summary>
    public decimal Available { get; init; }

    public decimal? ReorderLevel { get; init; }

    /// <summary>The stock an order fills up to: the target level, else the reorder level.</summary>
    public decimal Target { get; init; }

    /// <summary>What is ordered already and has not come yet.</summary>
    public decimal Ordered { get; init; }

    /// <summary>What drafts of orders have.</summary>
    public decimal Drafted { get; init; }

    /// <summary>What to order.</summary>
    public decimal Quantity { get; init; }

    /// <summary>The supplier: the preferred one, else the cheapest; null when no supplier has the item.</summary>
    public Guid? SupplierId { get; init; }

    public string? SupplierName { get; init; }

    /// <summary>The net price of one unit; null without a supplier.</summary>
    public decimal? Price { get; init; }

    public string? Currency { get; init; }

    /// <summary><see cref="Quantity"/> times <see cref="Price"/>, two places.</summary>
    public decimal? Amount { get; init; }

    /// <summary>The days the goods take.</summary>
    public int? LeadTimeDays { get; init; }
}

/// <summary>Which items of the proposal become orders (<c>POST reorder-proposal/orders</c>).</summary>
/// <param name="Items">The items; null or empty for every one that has a supplier.</param>
public sealed record ReorderOrdersInput(IReadOnlyList<Guid>? Items = null);

/// <summary>What became of a proposal.</summary>
public sealed record ReorderResultDto
{
    /// <summary>The drafts that were made, one for each supplier and currency.</summary>
    public IReadOnlyList<ReorderOrderDto> Orders { get; init; } = [];

    /// <summary>The items that needed nothing any more: somebody ordered them (or made a draft) meanwhile.</summary>
    public IReadOnlyList<Guid> Covered { get; init; } = [];

    /// <summary>The items no supplier has.</summary>
    public IReadOnlyList<Guid> WithoutSupplier { get; init; } = [];
}

/// <summary>A draft made from the proposal.</summary>
/// <param name="OrderId">The order.</param>
/// <param name="SupplierId">Its supplier.</param>
/// <param name="SupplierName">The name of the supplier.</param>
/// <param name="Lines">How many items it has.</param>
public sealed record ReorderOrderDto(Guid OrderId, Guid SupplierId, string? SupplierName, int Lines);
