using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Contracts.Lists;
using MatBiz.Domain;

namespace MatBiz.Contracts.Items;

/// <summary>What an item is: goods (stored and shipped) or a service (work, no stock, no weight).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ItemKind>))]
public enum ItemKind
{
    /// <summary>Something that is stored and shipped: it has a weight and a GTIN.</summary>
    Goods,

    /// <summary>Work or a licence: no stock, no weight, no GTIN.</summary>
    Service,
}

/// <summary>Whether an item is sold.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ItemStatus>))]
public enum ItemStatus
{
    /// <summary>Sold and offered.</summary>
    Active,

    /// <summary>Not offered for now.</summary>
    Inactive,

    /// <summary>No longer sold; kept for old documents.</summary>
    Discontinued,
}

/// <summary>An attribute of the variants of an item (<c>Größe</c>) and its values (<c>S</c>, <c>M</c>, <c>L</c>).</summary>
/// <param name="Name">The attribute.</param>
/// <param name="Values">Its values in their order.</param>
public sealed record VariantOption(string Name, IReadOnlyList<string> Values);

/// <summary>The attributes of a main item (at most 3, each with 1 to 20 values).</summary>
/// <param name="Options">The attributes; an empty list removes them.</param>
public sealed record VariantOptionsInput(IReadOnlyList<VariantOption> Options);

/// <summary>An item as pages and the API see it. Purchase price and margin only for whoever has <c>items.purchase_prices</c>.</summary>
public sealed record ItemDto
{
    /// <summary>The id (its <c>AppId</c>).</summary>
    public Guid Id { get; init; }

    /// <summary>The number (<c>A-00142</c>, <c>L-00004</c>).</summary>
    public string Number { get; init; } = string.Empty;

    public ItemKind Kind { get; init; }

    public ItemStatus Status { get; init; }

    public string Name { get; init; } = string.Empty;

    /// <summary>One or two sentences for lists and the text of a document line.</summary>
    public string? ShortDescription { get; init; }

    /// <summary>The long text (simple formatting: <c>## Heading</c>, <c>- point</c>, <c>**bold**</c>, <c>*italic*</c>).</summary>
    public string? Description { get; init; }

    /// <summary>The category; null for none.</summary>
    public Guid? CategoryId { get; init; }

    /// <summary>The name of the category.</summary>
    public string? Category { get; init; }

    /// <summary>The unit: a key of the value list <c>items.unit</c>.</summary>
    public string Unit { get; init; } = string.Empty;

    /// <summary>The label of the unit in the company's value list.</summary>
    public string UnitLabel { get; init; } = string.Empty;

    /// <summary>The sales price per unit, in <see cref="PriceMode"/>; null for none.</summary>
    public decimal? SalesPrice { get; init; }

    /// <summary>Whether <see cref="SalesPrice"/> and the further prices are net or gross.</summary>
    public PriceMode PriceMode { get; init; }

    /// <summary>The net purchase price; null without the right (or without one).</summary>
    public decimal? PurchasePrice { get; init; }

    /// <summary>The margin in percent of the net sales price; null without the right or a price.</summary>
    public decimal? Margin { get; init; }

    /// <summary>The rate class of the tax engine (<c>standard</c>, <c>reduced</c>, <c>zero</c> …), never a percent.</summary>
    public string RateClass { get; init; } = string.Empty;

    /// <summary>Whether the stock keeps count of it (never for a service).</summary>
    public bool TracksStock { get; init; }

    public string? Gtin { get; init; }

    public decimal? WeightKg { get; init; }

    public decimal? LengthCm { get; init; }

    public decimal? WidthCm { get; init; }

    public decimal? HeightCm { get; init; }

    /// <summary>How many units come in one package.</summary>
    public decimal? PackagingUnit { get; init; }

    public string? Manufacturer { get; init; }

    /// <summary>The number of the item at its manufacturer (MPN).</summary>
    public string? ManufacturerNumber { get; init; }

    /// <summary>The customs tariff number (digits only).</summary>
    public string? CustomsTariff { get; init; }

    /// <summary>The country of origin (two letters).</summary>
    public string? CountryOfOrigin { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public string? Remarks { get; init; }

    /// <summary>The main item of a variant; null for any other item.</summary>
    public Guid? ParentId { get; init; }

    /// <summary>On a main item: the attributes of its variants.</summary>
    public IReadOnlyList<VariantOption> VariantOptions { get; init; } = [];

    /// <summary>On a variant: its values (<c>{"Größe": "M"}</c>).</summary>
    public IReadOnlyDictionary<string, string> VariantValues { get; init; } = new Dictionary<string, string>();

    /// <summary>How many variants the item has.</summary>
    public int VariantCount { get; init; }

    /// <summary>The file of the main picture; null without pictures.</summary>
    public Guid? MainImageFileId { get; init; }

    /// <summary>The custom fields (<c>items.item</c>).</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>The revision: give it back when changing or deleting.</summary>
    public long Revision { get; init; }

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>One row of the list of items. Purchase price and margin only with <c>items.purchase_prices</c>.</summary>
public sealed record ItemListItem
{
    public Guid Id { get; init; }

    public string Number { get; init; } = string.Empty;

    public ItemKind Kind { get; init; }

    public ItemStatus Status { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Category { get; init; }

    /// <summary>The key of the unit.</summary>
    public string Unit { get; init; } = string.Empty;

    public decimal? SalesPrice { get; init; }

    public PriceMode PriceMode { get; init; }

    public decimal? PurchasePrice { get; init; }

    public decimal? Margin { get; init; }

    public string RateClass { get; init; } = string.Empty;

    public string? Gtin { get; init; }

    /// <summary>The main item of a variant.</summary>
    public Guid? ParentId { get; init; }

    /// <summary>On a variant: its values as text (<c>M / Rot</c>).</summary>
    public string? Variant { get; init; }

    public long Revision { get; init; }
}

/// <summary>
/// What a page or a client sends to create or change an item. Purchase price taken only from whoever has <c>items.purchase_prices</c>; for
/// everybody else the stored one stays. For a service, GTIN, weight, measures, customs data and <see cref="TracksStock"/> are dropped.
/// </summary>
public sealed record ItemInput
{
    /// <summary>The id a client chose for a new item (<c>POST</c>); ignored when changing.</summary>
    public Guid? Id { get; init; }

    /// <summary>A number of its own; empty: the next of the range of its kind (<c>items.goods</c>, <c>items.service</c>).</summary>
    public string? Number { get; init; }

    public ItemKind Kind { get; init; } = ItemKind.Goods;

    public ItemStatus Status { get; init; } = ItemStatus.Active;

    public string? Name { get; init; }

    public string? ShortDescription { get; init; }

    public string? Description { get; init; }

    public Guid? CategoryId { get; init; }

    /// <summary>A key (or label) of the value list <c>items.unit</c>; empty: the first fitting one.</summary>
    public string? Unit { get; init; }

    public decimal? SalesPrice { get; init; }

    /// <summary>Net or gross; null: the setting <c>items.priceMode</c> (new) or as it is (change).</summary>
    public PriceMode? PriceMode { get; init; }

    public decimal? PurchasePrice { get; init; }

    /// <summary>The rate class; null: the setting <c>items.defaultRateClass</c> (new) or as it is (change).</summary>
    public string? RateClass { get; init; }

    /// <summary>Whether the stock keeps count; null: yes for goods.</summary>
    public bool? TracksStock { get; init; }

    public string? Gtin { get; init; }

    public decimal? WeightKg { get; init; }

    public decimal? LengthCm { get; init; }

    public decimal? WidthCm { get; init; }

    public decimal? HeightCm { get; init; }

    public decimal? PackagingUnit { get; init; }

    public string? Manufacturer { get; init; }

    public string? ManufacturerNumber { get; init; }

    public string? CustomsTariff { get; init; }

    public string? CountryOfOrigin { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    public string? Remarks { get; init; }

    /// <summary>The custom fields (<c>{"material": "stahl"}</c>); left out, they stay as they are.</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>The revision the client saw (<c>PUT</c>); another one stored now is a conflict. Null checks nothing.</summary>
    public long? Revision { get; init; }

    /// <summary>The custom fields as a form posts them (key → texts); a page fills it, the API never.</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

/// <summary>What a new item starts with, and whether the company keeps purchase prices (<c>GET items/defaults</c>).</summary>
/// <param name="RateClass">The rate class: the setting <c>items.defaultRateClass</c> when the country of the company knows it, else <c>standard</c>.</param>
/// <param name="PriceMode">Net or gross: the setting <c>items.priceMode</c>.</param>
/// <param name="GoodsUnit">The key of the unit of goods; null when the company has no unit.</param>
/// <param name="ServiceUnit">The key of the unit of a service; null when the company has no unit.</param>
/// <param name="UsesPurchasePrices">The setting <c>items.usePurchasePrices</c>: without it nobody sees or changes a purchase price, whatever their rights.</param>
/// <param name="Kind">The kind a form starts with: the setting <c>items.defaultKind</c> (B-02). An item sent without a kind stays goods.</param>
public sealed record ItemDefaultsDto(string RateClass, PriceMode PriceMode, string? GoodsUnit, string? ServiceUnit, bool UsesPurchasePrices, ItemKind Kind = ItemKind.Goods);

/// <summary>A narrower list of items (<see cref="ToRequest"/>): the query of the API and of other callers.</summary>
/// <param name="Search">A text in number, name, GTIN or manufacturer's number.</param>
/// <param name="Kind">Only goods or services.</param>
/// <param name="Status">Only one status.</param>
/// <param name="CategoryId">Only one category (with its subcategories).</param>
/// <param name="Page">The page, from 1.</param>
public sealed record ItemQuery(string? Search = null, ItemKind? Kind = null, ItemStatus? Status = null, Guid? CategoryId = null, int Page = 1)
{
    /// <summary>The request of the list (K-12): <c>kind</c>, <c>status</c>, <c>category</c> as its filters.</summary>
    public ListRequest ToRequest()
    {
        var filters = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Kind is { } kind)
        {
            filters["kind"] = kind.ToString().ToLowerInvariant();
        }

        if (Status is { } status)
        {
            filters["status"] = status.ToString().ToLowerInvariant();
        }

        if (CategoryId is { } category)
        {
            filters["category"] = category.ToString("D");
        }

        return new ListRequest { Search = Search, Filters = filters, Page = Math.Max(1, Page), Stated = true };
    }
}

/// <summary>A category of items in a tree.</summary>
/// <param name="Id">The id (its <c>AppId</c>).</param>
/// <param name="Name">The name, unique among its siblings.</param>
/// <param name="Description">A description.</param>
/// <param name="ParentId">The category above; null for a root.</param>
/// <param name="SortOrder">The place among its siblings.</param>
/// <param name="Depth">The depth in the tree (0 for a root).</param>
/// <param name="ItemCount">How many items are in it (not counting subcategories).</param>
/// <param name="Revision">The revision.</param>
public sealed record CategoryDto(Guid Id, string Name, string? Description, Guid? ParentId, int SortOrder, int Depth, int ItemCount, long Revision);

/// <summary>What a page or a client sends to save a category.</summary>
/// <param name="Id">The category to change; null for a new one.</param>
/// <param name="Name">The name (required, at most 100 characters, unique among its siblings).</param>
/// <param name="Description">A description.</param>
/// <param name="ParentId">The category above; null for a root. Never the category itself or one below it.</param>
/// <param name="SortOrder">The place among its siblings.</param>
/// <param name="Revision">The revision the client saw (<c>PUT</c>); null checks nothing.</param>
public sealed record CategoryInput(Guid? Id, string? Name, string? Description = null, Guid? ParentId = null, int SortOrder = 0, long? Revision = null);

/// <summary>The body of a <c>DELETE</c>: the revision the client saw.</summary>
/// <param name="Revision">The revision; null checks nothing.</param>
public sealed record ItemRevisionInput(long? Revision);

/// <summary>The body of <c>PUT items/{id}/images/order</c>: the pictures in their new order.</summary>
/// <param name="Order">The ids of the pictures; the first becomes the main picture.</param>
public sealed record ItemImageOrderInput(IReadOnlyList<Guid> Order);

/// <summary>A further price of an item: from a quantity on, for a price group, in a period; in the price mode of the item.</summary>
/// <param name="Id">The id of the price.</param>
/// <param name="MinQuantity">From this quantity on.</param>
/// <param name="Price">The price per unit.</param>
/// <param name="PriceGroup">The key of the price group (<c>contacts.group</c>); null for everybody.</param>
/// <param name="PriceGroupLabel">Its label.</param>
/// <param name="ValidFrom">The first day; null for always.</param>
/// <param name="ValidTo">The last day; null for ever.</param>
public sealed record ItemPriceDto(Guid Id, decimal MinQuantity, decimal Price, string? PriceGroup, string? PriceGroupLabel, DateOnly? ValidFrom, DateOnly? ValidTo);

/// <summary>What a page or a client sends to add a further price.</summary>
/// <param name="MinQuantity">From this quantity on; null for 1.</param>
/// <param name="Price">The price per unit, in the price mode of the item.</param>
/// <param name="PriceGroup">A key of <c>contacts.group</c> (only while the module contacts is on); null for everybody.</param>
/// <param name="ValidFrom">The first day.</param>
/// <param name="ValidTo">The last day (not before the first).</param>
public sealed record ItemPriceInput(decimal? MinQuantity, decimal? Price, string? PriceGroup = null, DateOnly? ValidFrom = null, DateOnly? ValidTo = null)
{
    /// <summary>The id a client chose for the price: sent again, it answers the price that is there. Null lets the server choose.</summary>
    public Guid? Id { get; init; }
}

/// <summary>A picture of an item; the first in the order is the main picture.</summary>
/// <param name="Id">The id of the picture.</param>
/// <param name="FileId">The file (K-15) with the bytes.</param>
/// <param name="FileName">The name of the file.</param>
/// <param name="ContentType">PNG, JPEG, WebP or GIF.</param>
/// <param name="Size">The bytes.</param>
/// <param name="AltText">The text for whoever cannot see it.</param>
/// <param name="SortOrder">The place in the order.</param>
/// <param name="IsMain">Whether it is the main picture.</param>
public sealed record ItemImageDto(Guid Id, Guid FileId, string FileName, string ContentType, long Size, string? AltText, int SortOrder, bool IsMain);

/// <summary>
/// The payload of the events <c>items.item.created</c>, <c>.updated</c> (also after a change of prices or pictures) and <c>.deleted</c>
/// (version 1): what other modules need to know; never a price (the purchase price is protected, prices come from <c>IItemReader.LineAsync</c>).
/// </summary>
/// <param name="AppId">The item.</param>
/// <param name="Number">Its number.</param>
/// <param name="Kind">Goods or service.</param>
/// <param name="Name">Its name.</param>
/// <param name="Status">Its status.</param>
/// <param name="Unit">The key of its unit.</param>
/// <param name="RateClass">Its rate class.</param>
/// <param name="TracksStock">Whether the stock keeps count.</param>
/// <param name="ParentAppId">The main item of a variant.</param>
public sealed record ItemEvent(Guid AppId, string Number, ItemKind Kind, string Name, ItemStatus Status, string Unit, string RateClass, bool TracksStock, Guid? ParentAppId);
