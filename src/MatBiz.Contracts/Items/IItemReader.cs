using MatBiz.Domain;

namespace MatBiz.Contracts.Items;

/// <summary>The rights of the module <c>items</c> other modules ask about.</summary>
public static class ItemRights
{
    /// <summary>Seeing purchase prices (and so the margin of a document, V-05).</summary>
    public const string PurchasePrices = "items.purchase_prices";
}

/// <summary>
/// The read contract of the module <c>items</c> (ARCHITECTURE 4.3) for every other module: documents take text, unit, rate class and the price
/// that fits from <see cref="LineAsync"/>, the stock learns whether an item is counted. Nobody keeps a copy of prices. While the module is off
/// (or not installed) the kernel's empty implementation answers: <see cref="Available"/> is false and nothing is found. It works in the company
/// of the actor and checks no right of the module but <c>items.purchase_prices</c> for <see cref="ItemRef.PurchasePrice"/>: the caller checks
/// its own.
/// </summary>
public interface IItemReader
{
    /// <summary>Whether the module is on in the company: without it, the caller hides what needs items.</summary>
    bool Available { get; }

    /// <summary>An item (deleted ones are not found).</summary>
    Task<ItemRef?> FindAsync(Guid appId, CancellationToken ct = default);

    /// <summary>The items of <paramref name="appIds"/> that exist, in no particular order.</summary>
    Task<IReadOnlyList<ItemRef>> FindManyAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default);

    /// <summary>
    /// Active items for a picker: number and GTIN exactly, the name as a part of a word; at most <paramref name="max"/> (1 to 100), by number.
    /// </summary>
    Task<IReadOnlyList<ItemRef>> SearchAsync(string text, int max = 20, ItemKind? kind = null, CancellationToken ct = default);

    /// <summary>The item with exactly this number, whatever its status (deleted ones are not found): for a file that names items somebody has.</summary>
    Task<ItemRef?> FindByNumberAsync(string number, CancellationToken ct = default);

    /// <summary>
    /// What a document line takes from an item: its text, unit and rate class, and the price for the quantity, the price group and the day
    /// (the lowest that fits, <c>PriceRules.Resolve</c>) in the price mode the document asks for (converted at the rate of the class on the
    /// day of supply in the company's country, at 0 % for a small business). Null when the item does not exist.
    /// </summary>
    /// <exception cref="BizException"><c>tax_rate_missing</c>: the price must be converted and the class has no rate on the day of supply.</exception>
    Task<ItemLine?> LineAsync(ItemLineRequest request, CancellationToken ct = default);

    /// <summary>The pictures of an item, the main one first; empty when it does not exist.</summary>
    Task<IReadOnlyList<ItemImageDto>> ImagesAsync(Guid appId, CancellationToken ct = default);

    /// <summary>The variants of a main item, by number; empty for any other.</summary>
    Task<IReadOnlyList<ItemRef>> VariantsAsync(Guid appId, CancellationToken ct = default);

    /// <summary>
    /// Whether the one who acts sees purchase prices: the company keeps them (a setting of the module) and they have
    /// <see cref="ItemRights.PurchasePrices"/>. Whoever shows a cost made of them (the stock, W-01) asks this.
    /// </summary>
    bool SeesPurchasePrices { get; }

    /// <summary>
    /// Every item the stock keeps count of, by number, in short (W-01): those whose number, GTIN, manufacturer's number or name has
    /// <paramref name="search"/> in it, all of them without one. Items out of use are among them (they may still lie on a shelf), deleted ones are not.
    /// </summary>
    Task<IReadOnlyList<TrackedItem>> TrackedAsync(string? search = null, CancellationToken ct = default);
}

/// <summary>An item the stock keeps count of, in short (<see cref="IItemReader.TrackedAsync"/>).</summary>
/// <param name="AppId">The item.</param>
/// <param name="Number">Its number.</param>
/// <param name="Name">Its name.</param>
/// <param name="Category">The name of its category.</param>
/// <param name="UnitLabel">The label of its unit.</param>
/// <param name="PurchasePrice">The net purchase price, only for whoever sees them.</param>
public sealed record TrackedItem(Guid AppId, string Number, string Name, string? Category, string UnitLabel, decimal? PurchasePrice);

/// <summary>An item as other modules see it.</summary>
/// <param name="AppId">The item.</param>
/// <param name="Number">Its number.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">Goods or service.</param>
/// <param name="Status">Active, inactive, discontinued.</param>
/// <param name="Unit">The key of its unit (<c>items.unit</c>).</param>
/// <param name="RateClass">Its rate class.</param>
/// <param name="TracksStock">Whether the stock keeps count.</param>
/// <param name="Gtin">Its GTIN.</param>
/// <param name="Category">The name of its category.</param>
/// <param name="MainImageFileId">The file of its main picture.</param>
/// <param name="PurchasePrice">The net purchase price, only for whoever has <c>items.purchase_prices</c>.</param>
public sealed record ItemRef(
    Guid AppId,
    string Number,
    string Name,
    ItemKind Kind,
    ItemStatus Status,
    string Unit,
    string RateClass,
    bool TracksStock,
    string? Gtin,
    string? Category,
    Guid? MainImageFileId,
    decimal? PurchasePrice)
{
    /// <summary>The label of the unit in the company's value list.</summary>
    public string UnitLabel { get; init; } = string.Empty;

    /// <summary>The main item of a variant.</summary>
    public Guid? ParentAppId { get; init; }
}

/// <summary>What a document line asks of <see cref="IItemReader.LineAsync"/>.</summary>
/// <param name="ItemAppId">The item.</param>
/// <param name="Quantity">The quantity of the line.</param>
/// <param name="PriceGroup">The price group of the customer (<c>contacts.group</c>); null for none.</param>
/// <param name="Day">The day of the document (the period of a price).</param>
/// <param name="PriceMode">Whether the document is net or gross.</param>
public sealed record ItemLineRequest(Guid ItemAppId, decimal Quantity, string? PriceGroup, DateOnly Day, PriceMode PriceMode)
{
    /// <summary>The day whose rate converts the price (the last day of supply, <c>SupplyDay.Of</c>); null for <see cref="Day"/>.</summary>
    public DateOnly? SupplyDay { get; init; }
}

/// <summary>What a document line takes from an item, as a snapshot.</summary>
/// <param name="Number">The number of the item.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">Its short text.</param>
/// <param name="Unit">The key of its unit.</param>
/// <param name="UnitPrice">The price per unit in the price mode asked for; null when the item has no price.</param>
/// <param name="RateClass">Its rate class.</param>
/// <param name="TracksStock">Whether the stock keeps count.</param>
/// <param name="FromTier">Whether a further price (quantity, group, period) gave the price, not the sales price.</param>
public sealed record ItemLine(string Number, string Name, string? Description, string Unit, decimal? UnitPrice, string RateClass, bool TracksStock, bool FromTier)
{
    /// <summary>The label of the unit in the company's value list (what the document prints).</summary>
    public string UnitLabel { get; init; } = string.Empty;
}
