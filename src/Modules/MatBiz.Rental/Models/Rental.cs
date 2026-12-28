using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Rental.Models;

/// <summary>Something that is rented out, one piece or several alike (table <c>rental.RentalUnit</c>).</summary>
[RecordType(RentalNames.UnitRecord)]
internal sealed class RentalUnit : CompanyEntity
{
    public const int NumberLength = 40;

    public const int NameLength = 200;

    public const int SerialLength = 100;

    public const int ConditionLength = 1000;

    public const int TextLength = 4000;

    public string Number { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>The article its pieces are booked as in the stock (of the module items, no foreign key).</summary>
    [NoAudit]
    public Guid? ItemId { get; set; }

    /// <summary>The number and name of the article when the unit was saved last.</summary>
    public string? ItemName { get; set; }

    public string? SerialNumber { get; set; }

    public int Quantity { get; set; } = 1;

    /// <summary>The pieces that are damaged or missing.</summary>
    public int OutOfService { get; set; }

    public decimal DayPrice { get; set; }

    public decimal? WeekPrice { get; set; }

    public decimal? MonthPrice { get; set; }

    /// <summary>The deposit that is suggested for a piece; null for none said.</summary>
    public decimal? Deposit { get; set; }

    public string? Condition { get; set; }

    public bool IsAvailable { get; set; } = true;

    public string? Notes { get; set; }

    public RentalPrices Prices => new(DayPrice, WeekPrice, MonthPrice);

    /// <summary>The pieces that can be rented out at all.</summary>
    public int Pieces => IsAvailable ? Math.Max(0, Quantity - OutOfService) : 0;
}

/// <summary>A rental contract (table <c>rental.RentalContract</c>).</summary>
[RecordType(RentalNames.ContractRecord)]
internal sealed class RentalContract : CompanyEntity
{
    public const int NumberLength = 40;

    public const int TextLength = 4000;

    public const int ReasonLength = 500;

    public string Number { get; set; } = string.Empty;

    /// <summary>The customer (a contact of the module contacts, no foreign key).</summary>
    [NoAudit]
    public Guid ContactId { get; set; }

    /// <summary>Its name and address; they stay as they are once units are held.</summary>
    public string? ContactName { get; set; }

    public string? Addition { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? CountryCode { get; set; }

    /// <summary>The first day of the first line; without lines the day asked for.</summary>
    public DateOnly FromDate { get; set; }

    public DateOnly ToDate { get; set; }

    public RentalStatus Status { get; set; } = RentalStatus.Draft;

    public RentalCycle BillingCycle { get; set; } = RentalCycle.AtEnd;

    /// <summary>The deposit that was agreed; null takes what the units suggest.</summary>
    public decimal? AgreedDeposit { get; set; }

    public string? CancelReason { get; set; }

    public string? Notes { get; set; }
}

/// <summary>A unit on a contract (table <c>rental.RentalLine</c>).</summary>
internal sealed class RentalLine : CompanyEntity, IAuditChild
{
    public const int NoteLength = 1000;

    public long ContractId { get; set; }

    public RentalContract? Contract { get; set; }

    public long UnitId { get; set; }

    public RentalUnit? Unit { get; set; }

    public int Quantity { get; set; } = 1;

    public DateOnly FromDate { get; set; }

    public DateOnly ToDate { get; set; }

    /// <summary>The prices of a piece as they were agreed.</summary>
    public decimal DayPrice { get; set; }

    public decimal? WeekPrice { get; set; }

    public decimal? MonthPrice { get; set; }

    /// <summary>The deposit the unit suggested for a piece.</summary>
    public decimal? Deposit { get; set; }

    public DateOnly? HandedOutOn { get; set; }

    public DateOnly? ReturnedOn { get; set; }

    public RentalReturnState? ReturnState { get; set; }

    /// <summary>How many pieces are damaged or missing.</summary>
    public int AffectedQuantity { get; set; }

    public string? ReturnNote { get; set; }

    /// <summary>
    /// The article that leaves the stock with this line: the one of the unit when it was handed out while the stock was on. Null when the stock has nothing to do with it; what was
    /// handed out without the stock is never booked later.
    /// </summary>
    [NoAudit]
    public Guid? StockItemId { get; set; }

    /// <summary>When the stock booked it out (UTC); null while it has not.</summary>
    [NoAudit]
    public DateTime? StockOutDate { get; set; }

    /// <summary>When the stock booked it in again (UTC); null while it has not.</summary>
    [NoAudit]
    public DateTime? StockInDate { get; set; }

    public RentalPrices Prices => new(DayPrice, WeekPrice, MonthPrice);

    public RentalPeriod Period => new(FromDate, ToDate);

    /// <summary>Whether it was handed out and is not back.</summary>
    public bool IsOut => HandedOutOn is not null && ReturnedOn is null;

    public RecordRef AuditRoot => new(RentalNames.ContractRecord, Contract?.AppId ?? Guid.Empty);
}

/// <summary>Money of a deposit that came, went back or is kept (table <c>rental.RentalDeposit</c>).</summary>
internal sealed class RentalDeposit : CompanyEntity, IAuditChild
{
    public const int MethodLength = 100;

    public const int ReasonLength = 500;

    public const int TaxCaseLength = 60;

    public long ContractId { get; set; }

    public RentalContract? Contract { get; set; }

    public RentalDepositKind Kind { get; set; }

    public decimal Amount { get; set; }

    public DateOnly Date { get; set; }

    public string? Method { get; set; }

    public string? Reason { get; set; }

    /// <summary>The tax case somebody chose for what is kept when it goes into the next invoice; null when it does not.</summary>
    public string? InvoiceTaxCase { get; set; }

    /// <summary>The invoice, or its draft, it stands on.</summary>
    [NoAudit]
    public Guid? InvoiceId { get; set; }

    /// <summary>Its line there.</summary>
    [NoAudit]
    public Guid? InvoiceLineId { get; set; }

    public RecordRef AuditRoot => new(RentalNames.ContractRecord, Contract?.AppId ?? Guid.Empty);
}

/// <summary>
/// Days of a line that stand on an invoice or its draft (table <c>rental.RentalBilling</c>). The invoice has the history of its own; a row whose invoice is gone is deleted, and
/// its days can be billed again.
/// </summary>
internal sealed class RentalBilling : CompanyEntity, INotAudited, INotInChangeLog
{
    public long ContractId { get; set; }

    public RentalContract? Contract { get; set; }

    public long LineId { get; set; }

    public RentalLine? Line { get; set; }

    public DateOnly FromDate { get; set; }

    public DateOnly ToDate { get; set; }

    /// <summary>What the days cost without tax when the draft was made, for all pieces.</summary>
    public decimal Amount { get; set; }

    public Guid InvoiceId { get; set; }

    /// <summary>Its line there: when somebody takes it out, the contract says so.</summary>
    public Guid InvoiceLineId { get; set; }

    /// <summary>The number of the invoice once it is issued.</summary>
    public string? InvoiceNumber { get; set; }

    public RentalPeriod Period => new(FromDate, ToDate);
}
