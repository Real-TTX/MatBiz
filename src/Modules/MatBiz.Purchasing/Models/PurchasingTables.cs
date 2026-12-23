using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Purchasing.Models;

/// <summary>
/// What an item costs at a supplier (table <c>purchasing.SupplierCondition</c>): one row for each pair, exactly one of an item is the preferred one. Its
/// history stands at the item.
/// </summary>
[RecordType(PurchasingModule.ConditionType)]
internal sealed class SupplierCondition : CompanyEntity, IAuditChild
{
    public const int SkuLength = 100;

    /// <summary>The supplier (its <c>AppId</c> in the module contacts).</summary>
    [AuditRight(PurchasingRights.Read)]
    public Guid SupplierId { get; set; }

    /// <summary>The item (its <c>AppId</c> in the module items).</summary>
    public Guid ItemId { get; set; }

    [AuditRight(PurchasingRights.Read)]
    public string? SupplierSku { get; set; }

    /// <summary>The net price of one unit.</summary>
    [AuditRight(PurchasingRights.Read)]
    public decimal Price { get; set; }

    [AuditRight(PurchasingRights.Read)]
    public string Currency { get; set; } = "EUR";

    [AuditRight(PurchasingRights.Read)]
    public decimal MinQuantity { get; set; } = 1m;

    [AuditRight(PurchasingRights.Read)]
    public int LeadTimeDays { get; set; }

    [AuditRight(PurchasingRights.Read)]
    public bool IsPreferred { get; set; }

    public RecordRef AuditRoot => new(PurchasingModule.ItemType, ItemId);
}

/// <summary>What the company knows of a supplier beyond the contact (table <c>purchasing.SupplierProfile</c>); its history stands at the contact.</summary>
[RecordType(PurchasingModule.SupplierType)]
internal sealed class SupplierProfile : CompanyEntity, IAuditChild
{
    public const int AccountLength = 100;

    public const int ReasonLength = 500;

    /// <summary>The supplier (its <c>AppId</c> in the module contacts).</summary>
    public Guid SupplierId { get; set; }

    /// <summary>Our customer number there.</summary>
    [AuditRight(PurchasingRights.Read)]
    public string? CustomerAccount { get; set; }

    [AuditRight(PurchasingRights.Read)]
    public int? PaymentTermDays { get; set; }

    [AuditRight(PurchasingRights.Read)]
    public bool IsBlocked { get; set; }

    [AuditRight(PurchasingRights.Read)]
    public string? BlockReason { get; set; }

    public RecordRef AuditRoot => new(PurchasingModule.ContactType, SupplierId);
}
