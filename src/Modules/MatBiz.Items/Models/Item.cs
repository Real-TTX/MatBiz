using MatBiz.Contracts.Items;
using MatBiz.Domain;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;

namespace MatBiz.Items.Models;

/// <summary>
/// An item of a company (table <c>items.Item</c>, record type <c>items.item</c>): goods or a service with a number of its own. It carries the
/// rate class of the tax engine, never a percent; <see cref="PriceMode"/> says whether <see cref="SalesPrice"/> is net or gross.
/// </summary>
[RecordType(ItemsModule.ItemType)]
internal sealed class Item : CompanyEntity, IHasCustomValues
{
    public const int NumberLength = 40;
    public const int NameLength = 200;
    public const int ShortLength = 500;
    public const int DescriptionLength = 20000;
    public const int UnitLength = 60;
    public const int TextLength = 200;
    public const int MpnLength = 100;
    public const int RemarksLength = 4000;
    public const int TagCount = 20;
    public const int TagLength = 60;

    public string Number { get; set; } = string.Empty;

    public ItemKind Kind { get; set; } = ItemKind.Goods;

    public ItemStatus Status { get; set; } = ItemStatus.Active;

    public string Name { get; set; } = string.Empty;

    public string? ShortDescription { get; set; }

    /// <summary>The long text: stays out of the audit log.</summary>
    [NoAudit]
    public string? Description { get; set; }

    public long? CategoryId { get; set; }

    public ItemCategory? Category { get; set; }

    /// <summary>A key of the value list <c>items.unit</c>.</summary>
    public string Unit { get; set; } = string.Empty;

    public decimal? SalesPrice { get; set; }

    public PriceMode PriceMode { get; set; } = PriceMode.Net;

    /// <summary>The net purchase price: only whoever has <c>items.purchase_prices</c> sees and changes it, in the history too.</summary>
    [AuditRight(ItemsModule.PurchasePrices)]
    public decimal? PurchasePrice { get; set; }

    /// <summary>The rate class of the tax engine (<c>TaxRateClasses</c>).</summary>
    public string RateClass { get; set; } = string.Empty;

    public bool TracksStock { get; set; }

    public string? Gtin { get; set; }

    public decimal? WeightKg { get; set; }

    public decimal? LengthCm { get; set; }

    public decimal? WidthCm { get; set; }

    public decimal? HeightCm { get; set; }

    public decimal? PackagingUnit { get; set; }

    public string? Manufacturer { get; set; }

    public string? ManufacturerNumber { get; set; }

    public string? CustomsTariff { get; set; }

    public string? CountryOfOrigin { get; set; }

    public List<string> Tags { get; set; } = [];

    public string? Remarks { get; set; }

    /// <summary>The main item of a variant.</summary>
    public long? ParentId { get; set; }

    public Item? Parent { get; set; }

    /// <summary>On a main item: its attributes as JSON (<c>[{"name": "Größe", "values": ["S", "M"]}]</c>).</summary>
    public string? VariantOptions { get; set; }

    /// <summary>On a variant: its values as JSON (<c>{"Größe": "M"}</c>).</summary>
    public string? VariantValues { get; set; }

    public string? CustomValues { get; set; }

    public List<ItemPrice> Prices { get; set; } = [];

    public List<ItemImage> Images { get; set; } = [];
}
