using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Items.Models;

/// <summary>
/// A further price of an item (table <c>items.ItemPrice</c>): from a quantity on, for a price group (a key of <c>contacts.group</c>), in a
/// period; in the price mode of its item. Its changes stand in the history of the item.
/// </summary>
[RecordType("items.price")]
internal sealed class ItemPrice : CompanyEntity, IAuditChild
{
    public long ItemId { get; set; }

    public Item? Item { get; set; }

    /// <summary>The item outside the database (the root of the history).</summary>
    [NoAudit]
    public Guid ItemAppId { get; set; }

    public decimal MinQuantity { get; set; } = 1m;

    public decimal Price { get; set; }

    public string? PriceGroup { get; set; }

    public DateOnly? ValidFrom { get; set; }

    public DateOnly? ValidTo { get; set; }

    public RecordRef AuditRoot => new(ItemsModule.ItemType, ItemAppId);
}

/// <summary>A category of items in a tree (table <c>items.ItemCategory</c>); the name is unique among its siblings.</summary>
[RecordType(ItemsModule.CategoryType)]
internal sealed class ItemCategory : CompanyEntity
{
    public const int NameLength = 100;
    public const int DescriptionLength = 1000;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public long? ParentId { get; set; }

    public ItemCategory? Parent { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>A picture of an item (table <c>items.ItemImage</c>): a file of K-15; exactly one is the main picture while there are any.</summary>
[RecordType("items.image")]
internal sealed class ItemImage : CompanyEntity, IAuditChild
{
    public const int AltLength = 200;

    public long ItemId { get; set; }

    public Item? Item { get; set; }

    /// <summary>The item outside the database (the root of the history).</summary>
    [NoAudit]
    public Guid ItemAppId { get; set; }

    /// <summary>The file (<c>AppId</c> of the kernel's file) with the bytes.</summary>
    public Guid FileId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long Size { get; set; }

    public string? AltText { get; set; }

    public int SortOrder { get; set; }

    public bool IsMain { get; set; }

    public RecordRef AuditRoot => new(ItemsModule.ItemType, ItemAppId);
}
