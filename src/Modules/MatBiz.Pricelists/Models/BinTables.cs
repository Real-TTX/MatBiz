using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Pricelists.Models;

/// <summary>A storage bin of a location (table <c>pricelists.Bin</c>).</summary>
[RecordType(PricelistNames.BinRecord)]
internal sealed class Bin : CompanyEntity
{
    public const int CodeLength = 30;

    public const int NameLength = 200;

    /// <summary>The location (its <c>AppId</c> in the module stock).</summary>
    public Guid LocationId { get; set; }

    /// <summary>The short name, unique in the location.</summary>
    public string Code { get; set; } = string.Empty;

    public string? Name { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>The bin of an item in a location (table <c>pricelists.ItemBin</c>), at most one; its history stands at the item.</summary>
[RecordType(PricelistsModule.ItemBinType)]
internal sealed class ItemBin : CompanyEntity, IAuditChild, INotInChangeLog
{
    /// <summary>The item (its <c>AppId</c> in the module items).</summary>
    public Guid ItemId { get; set; }

    /// <summary>The location (its <c>AppId</c> in the module stock).</summary>
    public Guid LocationId { get; set; }

    [NoAudit]
    public long BinId { get; set; }

    public Bin? Bin { get; set; }

    /// <summary>The short name of the bin when the item got it, for the history.</summary>
    public string BinCode { get; set; } = string.Empty;

    public RecordRef AuditRoot => new(PricelistsModule.ItemType, ItemId);
}
