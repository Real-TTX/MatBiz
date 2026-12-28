using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Records;
using MatBiz.Domain;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Pricelists.Models;

/// <summary>A price list (table <c>pricelists.PriceList</c>).</summary>
[RecordType(PricelistNames.ListRecord)]
internal sealed class PriceList : CompanyEntity
{
    public const int CodeLength = 30;

    public const int NameLength = 200;

    public const int NotesLength = 2000;

    /// <summary>The short name, unique in the company.</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Currency { get; set; } = "EUR";

    public PriceMode PriceMode { get; set; }

    public DateOnly? ValidFrom { get; set; }

    public DateOnly? ValidTo { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>What it takes off the item's own price where it has no price of its own.</summary>
    [AuditRight(PricelistRights.Read)]
    public decimal? DiscountPercent { get; set; }

    public string? Notes { get; set; }

    public List<PriceListLine> Lines { get; } = [];

    public List<PriceListAssignment> Assignments { get; } = [];
}

/// <summary>A price of a list (table <c>pricelists.PriceListLine</c>); its history stands at the list. Clients see a change of it at the list.</summary>
[RecordType(PricelistsModule.LineType)]
internal sealed class PriceListLine : CompanyEntity, IAuditChild, INotInChangeLog
{
    public long PriceListId { get; set; }

    public PriceList? PriceList { get; set; }

    /// <summary>The list outside the database (the root of the history).</summary>
    [NoAudit]
    public Guid ListAppId { get; set; }

    /// <summary>The item (its <c>AppId</c> in the module items).</summary>
    public Guid ItemId { get; set; }

    public decimal MinQuantity { get; set; } = 1m;

    /// <summary>The price of one unit in currency and price mode of the list.</summary>
    [AuditRight(PricelistRights.Read)]
    public decimal Price { get; set; }

    public RecordRef AuditRoot => new(PricelistNames.ListRecord, ListAppId);
}

/// <summary>Whom a list is for (table <c>pricelists.PriceListAssignment</c>): a contact or a price group; its history stands at the list.</summary>
[RecordType(PricelistsModule.AssignmentType)]
internal sealed class PriceListAssignment : CompanyEntity, IAuditChild, INotInChangeLog
{
    public const int GroupLength = 60;

    public long PriceListId { get; set; }

    public PriceList? PriceList { get; set; }

    /// <summary>The list outside the database (the root of the history).</summary>
    [NoAudit]
    public Guid ListAppId { get; set; }

    /// <summary>The contact (its <c>AppId</c> in the module contacts); null for a group.</summary>
    public Guid? ContactId { get; set; }

    /// <summary>The key of the price group (value list <c>contacts.group</c>); null for a contact.</summary>
    public string? PriceGroup { get; set; }

    /// <summary>The place among the lists of the same contact or group; the smallest comes first.</summary>
    public int Rank { get; set; } = 1;

    public RecordRef AuditRoot => new(PricelistNames.ListRecord, ListAppId);
}
