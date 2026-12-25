using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Pos.Models;

/// <summary>A till (table <c>pos.Register</c>). It is switched off, never deleted: its shifts and closings stay.</summary>
[RecordType(PosNames.Register)]
internal sealed class Register : CompanyEntity
{
    /// <summary>The longest name.</summary>
    public const int NameLength = 100;

    /// <summary>The longest code.</summary>
    public const int CodeLength = 20;

    public string Name { get; set; } = string.Empty;

    /// <summary>The short code, once per company.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The location in the stock the goods leave from; null for the default one.</summary>
    public Guid? LocationAppId { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>The number of the last closing: the next one is one more, in the transaction that closes the shift.</summary>
    [NoAudit]
    public long LastClosing { get; set; }

    /// <summary>What was counted at the last closing.</summary>
    [NoAudit]
    public decimal? LastCounted { get; set; }
}

/// <summary>A key of the till that sells an item with one tap (table <c>pos.QuickKey</c>).</summary>
internal sealed class QuickKey : CompanyEntity, INotAudited
{
    /// <summary>The longest text and the longest group.</summary>
    public const int LabelLength = 60;

    /// <summary>The till; null for every till.</summary>
    public long? RegisterId { get; set; }

    public Register? Register { get; set; }

    /// <summary>The item in the module <c>items</c>.</summary>
    public Guid ItemAppId { get; set; }

    /// <summary>A text of its own; null for the name of the item.</summary>
    public string? Label { get; set; }

    public string? Group { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>From the opening of a till to its closing (table <c>pos.Shift</c>). One is open per till at most; a closed one never changes again.</summary>
[RecordType(PosNames.Shift)]
internal sealed class Shift : CompanyEntity
{
    public long RegisterId { get; set; }

    public Register Register { get; set; } = null!;

    public TillShiftState State { get; set; }

    /// <summary>The currency of every sale in it.</summary>
    public string Currency { get; set; } = string.Empty;

    /// <summary>When it was opened (UTC).</summary>
    public DateTime OpenedDate { get; set; }

    public long? OpenedById { get; set; }

    public decimal OpeningCash { get; set; }

    /// <summary>When it was closed (UTC).</summary>
    public DateTime? ClosedDate { get; set; }

    public long? ClosedById { get; set; }

    public decimal? ExpectedCash { get; set; }

    public decimal? CountedCash { get; set; }

    public decimal? Difference { get; set; }

    /// <summary>The number of the closing at this till, without gaps from 1.</summary>
    public long? ClosingNumber { get; set; }

    /// <summary>The report as it was at the closing (<c>jsonb</c>, a <see cref="PosShiftReportDto"/>).</summary>
    [NoAudit]
    public string? ClosingData { get; set; }
}

/// <summary>Whether the goods of a sale were booked in the stock.</summary>
internal enum GoodsState
{
    /// <summary>There is nothing to book: the stock was off, or none of the items is counted there.</summary>
    None = 0,

    /// <summary>They wait.</summary>
    Pending = 1,

    /// <summary>They were booked.</summary>
    Booked = 2,
}

/// <summary>
/// A sale or its cancellation (table <c>pos.Sale</c>), written in the transaction that issues its receipt: there is no receipt without a sale and no sale without a receipt. Its
/// <c>AppId</c> is the one of the receipt, whose history the core of the documents writes. Nothing of it ever changes but <see cref="Goods"/>.
/// </summary>
[RecordType(PosNames.Receipt)]
internal sealed class Sale : CompanyEntity, INotAudited
{
    /// <summary>The longest key of a client.</summary>
    public const int KeyLength = 100;

    /// <summary>The longest number, name and code.</summary>
    public const int TextLength = 200;

    /// <summary>The longest reason of a cancellation.</summary>
    public const int ReasonLength = 500;

    public long ShiftId { get; set; }

    public Shift Shift { get; set; } = null!;

    public long RegisterId { get; set; }

    public Register Register { get; set; } = null!;

    public TillSaleKind Kind { get; set; }

    /// <summary>The number of the receipt.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>The sale a cancellation takes back; once at most.</summary>
    public long? OriginalId { get; set; }

    public Sale? Original { get; set; }

    /// <summary>The contact in the module <c>contacts</c>.</summary>
    public Guid? ContactAppId { get; set; }

    /// <summary>Its name on the receipt.</summary>
    public string? ContactName { get; set; }

    public string Currency { get; set; } = string.Empty;

    public decimal Net { get; set; }

    public decimal Tax { get; set; }

    /// <summary>What rounding to the coins of the country added.</summary>
    public decimal Rounding { get; set; }

    /// <summary>What was paid; negative for a cancellation.</summary>
    public decimal Total { get; set; }

    /// <summary>Net and tax per case and rate as on the receipt (<c>jsonb</c>, a list of <see cref="PosTaxDto"/>).</summary>
    public string Taxes { get; set; } = "[]";

    /// <summary>What was handed over.</summary>
    public decimal Tendered { get; set; }

    public decimal Change { get; set; }

    /// <summary>When the first item was taken (UTC).</summary>
    public DateTime StartedDate { get; set; }

    /// <summary>When it was paid (UTC).</summary>
    public DateTime FinishedDate { get; set; }

    /// <summary>The key of the client, once per company: the same sale sent again is this one.</summary>
    public string ClientKey { get; set; } = string.Empty;

    /// <summary>The hash of what was sent with the key: another sale with the same key is refused, never taken for this one.</summary>
    public string Fingerprint { get; set; } = string.Empty;

    /// <summary>What the technical security device answered (<c>jsonb</c>, X-05); null without one.</summary>
    public string? SignatureData { get; set; }

    /// <summary>Whether the receipt says that it is only practice.</summary>
    public bool IsTraining { get; set; }

    public string? Reason { get; set; }

    /// <summary>The location in the stock the goods left from and go back to; null for the default one.</summary>
    public Guid? LocationAppId { get; set; }

    /// <summary>Whether its goods were booked in the stock.</summary>
    public GoodsState Goods { get; set; }

    /// <summary>Its items with serial numbers or batches: until its goods are booked nobody else may sell one of them.</summary>
    public Guid[] TrackedItems { get; set; } = [];

    public List<SalePayment> Payments { get; } = [];
}

/// <summary>What a way to pay pays of a sale (table <c>pos.SalePayment</c>); the rows of a sale add up to its total. Never changed.</summary>
internal sealed class SalePayment : CompanyEntity, INotAudited
{
    /// <summary>The longest reference.</summary>
    public const int ReferenceLength = 100;

    public long SaleId { get; set; }

    public Sale Sale { get; set; } = null!;

    public TenderKind Kind { get; set; }

    /// <summary>What it pays; negative when it goes back.</summary>
    public decimal Amount { get; set; }

    /// <summary>What was handed over.</summary>
    public decimal Given { get; set; }

    /// <summary>The number of a voucher or a card slip.</summary>
    public string? Reference { get; set; }
}

/// <summary>Cash that went into the drawer or out of it without a sale (table <c>pos.CashMovement</c>). Never changed.</summary>
internal sealed class CashMovement : CompanyEntity, IAuditChild
{
    /// <summary>The longest reason.</summary>
    public const int ReasonLength = 200;

    public long ShiftId { get; set; }

    public Shift Shift { get; set; } = null!;

    /// <summary>The shift, for the history: it is read without the navigation.</summary>
    [NoAudit]
    public Guid ShiftAppId { get; set; }

    public CashMoveKind Kind { get; set; }

    public decimal Amount { get; set; }

    public string Reason { get; set; } = string.Empty;

    /// <summary>When (UTC).</summary>
    public DateTime MovedDate { get; set; }

    public RecordRef AuditRoot => new(PosNames.Shift, ShiftAppId);
}
