using MatBiz.Contracts.Records;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Tracking.Models;

/// <summary>How an item is tracked (table <c>tracking.ItemTracking</c>): one row for each item somebody set.</summary>
[RecordType(TrackingModule.SetupType)]
internal sealed class ItemTracking : CompanyEntity, IAuditChild
{
    /// <summary>The item (its <c>AppId</c> in the module items).</summary>
    public Guid ItemAppId { get; set; }

    public TrackingMode Mode { get; set; }

    public bool BestBeforeRequired { get; set; }

    /// <summary>How many days before the date people are told; null for the setting of the company.</summary>
    public int? WarnDays { get; set; }

    /// <summary>A change stands in the history of the item.</summary>
    public RecordRef AuditRoot => new(TrackingModule.ItemType, ItemAppId);
}

/// <summary>
/// How far the module read the journal of the stock for an item (table <c>tracking.TrackingPosition</c>): every movement up to it has its entries, every later one
/// is still to come. Apart from <see cref="ItemTracking"/>, whose revision a person names when changing it.
/// </summary>
internal sealed class TrackingPosition : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public long CompanyId { get; set; }

    public Guid ItemAppId { get; set; }

    public long Sequence { get; set; }
}

/// <summary>A batch (table <c>tracking.Batch</c>): made by the first goods receipt that names it, or by hand. Its number is unique for its item.</summary>
[RecordType(TrackingNames.BatchRecord)]
internal sealed class Batch : CompanyEntity
{
    public const int SupplierBatchLength = 100;

    public const int NoteLength = 1000;

    public const int ReasonLength = 300;

    public Guid ItemAppId { get; set; }

    public string Number { get; set; } = string.Empty;

    public DateOnly? BestBefore { get; set; }

    public DateOnly? ProducedOn { get; set; }

    public string? SupplierBatch { get; set; }

    public string? Note { get; set; }

    public bool IsBlocked { get; set; }

    public string? BlockReason { get; set; }

    /// <summary>The best before date people were told of; null while nobody was.</summary>
    [NoAudit]
    public DateOnly? WarnedDate { get; set; }
}

/// <summary>A serial number (table <c>tracking.Serial</c>). Its entries say what happened to it, so it is not audited.</summary>
[RecordType(TrackingNames.SerialRecord)]
internal sealed class Serial : CompanyEntity, INotAudited
{
    public Guid ItemAppId { get; set; }

    public string Number { get; set; } = string.Empty;

    public SerialStatus Status { get; set; }

    public long? BatchId { get; set; }

    public Batch? Batch { get; set; }

    /// <summary>Where it lies; null once it left.</summary>
    public Guid? LocationAppId { get; set; }
}

/// <summary>What is there of a batch at a location (table <c>tracking.BatchLevel</c>): never below zero, written only while the item is held.</summary>
internal sealed class BatchLevel : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public long CompanyId { get; set; }

    public long BatchId { get; set; }

    public Batch Batch { get; set; } = null!;

    public Guid LocationAppId { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>
/// A number an issued delivery note names whose goods did not move yet (table <c>tracking.TrackingClaim</c>): no other document may take it. It is deleted once the
/// goods left or the note is cancelled.
/// </summary>
internal sealed class TrackingClaim : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public long CompanyId { get; set; }

    /// <summary>The delivery note.</summary>
    public Guid DocumentAppId { get; set; }

    public string? DocumentNumber { get; set; }

    /// <summary>The order it was made from.</summary>
    public Guid? OrderAppId { get; set; }

    public Guid LineAppId { get; set; }

    public Guid ItemAppId { get; set; }

    /// <summary>The serial number or the batch.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>How much of it still lies there for the note.</summary>
    public decimal Quantity { get; set; }
}

/// <summary>
/// The numbers of a movement of the stock (table <c>tracking.TrackingEntry</c>): added, never deleted. The entries of a movement that are not replaced always give its
/// quantity. One that waited is replaced by those that name the numbers; nothing else of an entry changes.
/// </summary>
internal sealed class TrackingEntry : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public const int LabelLength = 200;

    public const int NameLength = 300;

    public const int KeyLength = 100;

    public long CompanyId { get; set; }

    public Guid MovementAppId { get; set; }

    /// <summary>The place of the movement in the journal of the stock.</summary>
    public long Sequence { get; set; }

    public Guid ItemAppId { get; set; }

    public Guid LocationAppId { get; set; }

    /// <summary>The name of the location as it was.</summary>
    public string? LocationName { get; set; }

    public StockMovementKind Kind { get; set; }

    public long? BatchId { get; set; }

    public Batch? Batch { get; set; }

    public long? SerialId { get; set; }

    public Serial? Serial { get; set; }

    /// <summary>What came in (positive) or went out (negative).</summary>
    public decimal Quantity { get; set; }

    public TrackingEntryState State { get; set; }

    /// <summary>The kind of the document whose goods moved; null for none.</summary>
    public string? DocumentType { get; set; }

    public Guid? DocumentAppId { get; set; }

    public string? DocumentNumber { get; set; }

    public Guid? LineAppId { get; set; }

    public Guid? ContactAppId { get; set; }

    public string? ContactName { get; set; }

    /// <summary>What was booked together (<see cref="StockJournalEntry.Booking"/>).</summary>
    public Guid? Booking { get; set; }

    /// <summary>The day of the movement.</summary>
    public DateOnly MovementDate { get; set; }

    public DateTime BookedAt { get; set; }

    /// <summary>The other half of a transfer; null for anything else.</summary>
    public Guid? PairMovementAppId { get; set; }

    /// <summary>The entry this one takes back (its <c>AppId</c>).</summary>
    public Guid? ReversalOfId { get; set; }

    /// <summary>The first of the entries that stand for this one now (its <c>AppId</c>); null while it counts.</summary>
    public Guid? ReplacedById { get; set; }

    /// <summary>The numbers that were named and cannot be, one in each line.</summary>
    public string? Wanted { get; set; }

    /// <summary>How much nobody named a number for although <see cref="Wanted"/> says some: that part may be of any batch.</summary>
    public decimal Unnamed { get; set; }

    /// <summary>Why the first of them cannot be: a key of the text catalogue.</summary>
    public string? ReasonKey { get; set; }

    /// <summary>The values of <see cref="ReasonKey"/>, one in each line.</summary>
    public string? ReasonArgs { get; set; }
}
