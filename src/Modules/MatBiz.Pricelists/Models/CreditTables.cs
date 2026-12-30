using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;

namespace MatBiz.Pricelists.Models;

/// <summary>
/// Credit limit and delivery block of a customer (table <c>pricelists.CreditAccount</c>), one row for each contact. Its <c>AppId</c> is that of the contact, its history
/// stands there.
/// </summary>
[RecordType(PricelistsModule.CreditType)]
internal sealed class CreditAccount : CompanyEntity, IAuditChild
{
    public const int ReasonLength = 500;

    public const int NotesLength = 2000;

    /// <summary>The customer (its <c>AppId</c> in the module contacts).</summary>
    public Guid ContactId { get; set; }

    /// <summary>Its own limit in the currency of the company; null for the one of the settings.</summary>
    [AuditRight(PricelistRights.Credit)]
    public decimal? CreditLimit { get; set; }

    /// <summary>No limit, whatever the settings say.</summary>
    [AuditRight(PricelistRights.Credit)]
    public bool IsUnlimited { get; set; }

    [AuditRight(PricelistRights.Credit)]
    public bool IsBlocked { get; set; }

    [AuditRight(PricelistRights.Credit)]
    public string? BlockReason { get; set; }

    [AuditRight(PricelistRights.Credit)]
    public string? Notes { get; set; }

    public RecordRef AuditRoot => new(PricelistsModule.ContactType, ContactId);
}

/// <summary>
/// An order that was confirmed over the credit limit or for a blocked customer, or a delivery note issued for a blocked one (table <c>pricelists.CreditException</c>): once
/// for each document, written in the transaction that issues it. Its history stands at the document and says who did it.
/// </summary>
[RecordType(PricelistsModule.ExceptionType)]
internal sealed class CreditException : CompanyEntity, IAuditChild, INotInChangeLog
{
    /// <summary>The order or the delivery note.</summary>
    public Guid DocumentAppId { get; set; }

    /// <summary>The customer.</summary>
    public Guid ContactId { get; set; }

    /// <summary>The limit then; null when only the block was the reason.</summary>
    [AuditRight(PricelistRights.Credit)]
    public decimal? CreditLimit { get; set; }

    /// <summary>What was known to be open with the order; null when only the block was looked at.</summary>
    [AuditRight(PricelistRights.Credit)]
    public decimal? Used { get; set; }

    [AuditRight(PricelistRights.Credit)]
    public bool IsBlocked { get; set; }

    /// <summary>Whether it would have been refused but for the right to override it.</summary>
    public bool Overridden { get; set; }

    public RecordRef AuditRoot => new(DocumentRecord.Type, DocumentAppId);
}
